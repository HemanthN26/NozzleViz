import logging
import math
import os
import time
from pathlib import Path
from typing import Any, Callable, Dict, Mapping, Optional
from uuid import uuid4

import numpy as np

import cd_nozzle_solver_v2 as v2
import plan_plume_mesh as plume_mesh_planner
from nozzleviz_solver_config import (
    SUPER_ELLIPSE,
    CEE_FIXED_GEOMETRY_KEYS,
    UNITY_PROFILE_TO_V2,
    V2_NUMERICS,
    V2_PLUME,
    V2_RUNTIME_RUN_DIR_NAME,
    V2_STAGED_PLUME_COMMON,
    V2_STAGED_PLUME_PLANNER,
    V2_STAGED_PLUME_STAGE_CONTROLS,
)

logger = logging.getLogger("nozzleviz.backend")
RUNTIME_RUN_ROOT = Path(__file__).resolve().parent / V2_RUNTIME_RUN_DIR_NAME
STAGE_RESIDUAL_HISTORY_SAMPLE_LIMIT = 1000


class StageInitializationError(RuntimeError):
    pass


class StageCheckpointError(RuntimeError):
    pass


class SolverSerializationError(RuntimeError):
    pass


class _InteractiveStageStop(BaseException):
    pass


ProgressCallback = Optional[Callable[[Mapping[str, Any]], None]]


def _report_progress(progress_callback: ProgressCallback, run_id: str, **payload: Any) -> None:
    if progress_callback is None:
        return

    try:
        progress_callback({"runId": run_id, **payload})
    except Exception:
        logger.exception("[Backend][run=%s] Solver progress callback failed", run_id)


def _residual_history_samples(history, interval: int = 250, extra_iterations=()):
    samples = []
    if not history:
        return samples

    interval = max(1, int(interval))
    wanted = {1}
    for iteration in extra_iterations or ():
        if iteration is not None:
            wanted.add(int(iteration))

    for iteration, relative_residual in history:
        iteration = int(iteration)
        if iteration in wanted or iteration % interval == 0:
            samples.append(
                {
                    "iteration": iteration,
                    "relativeResidual": float(relative_residual),
                }
            )

    final_iteration = int(history[-1][0])
    if samples and samples[-1]["iteration"] == final_iteration:
        return samples
    if final_iteration not in {sample["iteration"] for sample in samples}:
        samples.append(
            {
                "iteration": final_iteration,
                "relativeResidual": float(history[-1][1]),
            }
        )
    return samples


UNITY_RANGES = {
    "outletDiameter": (2.2, 20.0),
    "diffuserLength": (2.0, 100.0),
    "inletTemperatureK": (2200.0, 2500.0),
    "inletPressureBar": (10.0, 30.0),
}


def get_configured_solver_mode() -> str:
    return "v2"

def solve_unity_case(
    request: Mapping[str, Any],
    solver_mode: str = None,
    run_id: str = "-",
    progress_callback: ProgressCallback = None,
) -> Dict[str, Any]:
    if solver_mode not in (None, "v2"):
        raise ValueError("V2 is the only supported NozzleViz solver.")

    values = _extract_values(request)
    _validate_values(values)

    solver_profile = UNITY_PROFILE_TO_V2[values["diffuserProfile"]]
    p0 = values["inletPressureBar"] * 100000.0
    T0 = values["inletTemperatureK"]
    return _run_staged_solver_case(
        values,
        solver_profile,
        p0,
        T0,
        _production_case_settings(),
        run_id,
        dry_run=False,
        progress_callback=progress_callback,
    )


def continue_unity_case_to_convergence(
    request: Mapping[str, Any],
    run_id: str,
    progress_callback: ProgressCallback = None,
) -> Dict[str, Any]:
    values = _extract_values(request)
    _validate_values(values)

    solver_profile = UNITY_PROFILE_TO_V2[values["diffuserProfile"]]
    p0 = values["inletPressureBar"] * 100000.0
    T0 = values["inletTemperatureK"]
    settings = _production_case_settings()
    plume_enabled = bool(settings["plume_enabled"])
    plume_length = float(settings["plume_factor"]) * values["diffuserLength"] if plume_enabled else 0.0
    ambient_pressure = float(settings["p_amb"])
    ambient_temperature = float(settings["T_amb"])
    farfield_height = (
        max(values["outletDiameter"], 0.5 * values["outletDiameter"] + 0.12 * plume_length)
        if plume_enabled
        else 0.5 * values["outletDiameter"]
    )
    stages = _build_stage_plan(values, solver_profile, plume_enabled, run_id, settings)
    if len(stages) < 2:
        return _build_planning_failure_response(
            values,
            solver_profile,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            settings,
            "Continuation requires a completed request-local coarse checkpoint.",
        )

    request_dir = _request_runtime_dir(run_id)
    checkpoint_path = request_dir / "case.npz"
    gas = v2.Gas("air", "tpg", None, R_override=None, T0_ref=T0)
    stage = stages[1]
    stage_index = 1
    stage_pass = 0
    previous_time_limit_iterations = None
    march_start = time.perf_counter()

    try:
        while True:
            mesh, iso, cfg, th = _build_stage_context(
                values,
                solver_profile,
                p0,
                T0,
                ambient_pressure,
                ambient_temperature,
                plume_enabled,
                plume_length,
                farfield_height,
                gas,
                stage,
                settings,
            )
            U, it0, res0, history, converged_from_checkpoint, initialization = _load_stage_initial_state(
                checkpoint_path,
                mesh,
                gas,
                cfg,
                th,
                stage_index,
                run_id,
                settings,
            )
            if initialization != "same-shape-restart":
                raise StageInitializationError(
                    "Continuation must resume the same request-local coarse mesh; "
                    f"got initialization={initialization}."
                )

            stage_start = time.perf_counter()
            _report_progress(
                progress_callback,
                run_id,
                state="running",
                message="Continuing coarse solve to true convergence.",
                stage="stage1-continue-to-convergence",
                stageIndex=stage_index,
                stagePass=stage_pass,
                mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                cfl=float(cfg["cfl"]),
                initialization=initialization,
                iteration=int(it0),
                residual=float(history[-1][1]) if history else None,
                targetResidual=float(cfg["tol"]),
                converged=bool(converged_from_checkpoint),
                stageCount=2,
            )
            if converged_from_checkpoint:
                iterations = it0
                converged = True
            else:
                U, iterations, res0, history, converged = v2.march(
                    U,
                    mesh,
                    gas,
                    cfg,
                    it0,
                    res0,
                    history,
                    stage["wall_limit"],
                    None,
                )

            residual = float(history[-1][1]) if history else 1.0
            _save_stage_checkpoint(checkpoint_path, U, iterations, res0, history, converged)
            stopped_by_time_limit = bool(
                not converged and stage["wall_limit"] is not None and iterations < cfg["max_iter"]
            )
            _report_progress(
                progress_callback,
                run_id,
                state="running",
                message=(
                    "Continue-to-convergence pass reached wall-clock limit."
                    if stopped_by_time_limit
                    else "Continue-to-convergence pass completed."
                ),
                stage="stage1-continue-to-convergence",
                stageIndex=stage_index,
                stagePass=stage_pass,
                mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                cfl=float(cfg["cfl"]),
                initialization=initialization,
                iteration=int(iterations),
                residual=residual,
                targetResidual=float(cfg["tol"]),
                converged=bool(converged),
                timeLimitStop=stopped_by_time_limit,
                stageRuntimeSeconds=time.perf_counter() - stage_start,
                stageCount=2,
                residualHistorySamples=_residual_history_samples(
                    history,
                    settings.get("residual_sample_interval", 250),
                    (iterations,),
                ),
            )

            if converged or not stopped_by_time_limit:
                break
            if previous_time_limit_iterations is not None and iterations <= previous_time_limit_iterations:
                raise StageInitializationError(
                    "Continue-to-convergence reached the wall-clock limit without advancing iterations."
                )
            previous_time_limit_iterations = iterations
            stage_pass += 1
    except (StageInitializationError, StageCheckpointError, SystemExit) as exc:
        failure_mesh = mesh if "mesh" in locals() else _build_failure_mesh(
            values,
            solver_profile,
            plume_enabled,
            plume_length,
            farfield_height,
            stage,
            settings,
        )
        return _build_solver_failure_response(
            values,
            solver_profile,
            failure_mesh,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            settings,
            message=str(exc),
            error_type=type(exc).__name__,
        )

    runtime = time.perf_counter() - march_start
    metadata = {
        "visualizationStage": "stage1-continue-to-convergence",
        "visualizationStageIndex": stage_index,
        "visualizationStagePass": stage_pass,
        "visualizationNx": int(mesh.nx_noz),
        "visualizationNy": int(mesh.ny),
        "visualizationNpl": int(mesh.nx_plume),
        "visualizationResidualThreshold": settings["visualization_residual_threshold"],
        "visualizationBestResidual": residual if not converged else None,
        "visualizationBestIteration": int(iterations) if not converged else None,
        "finiteNonConvergedVisualization": bool(not converged),
        "continuationToConvergence": True,
        "residualHistorySamples": _residual_history_samples(
            history,
            settings.get("residual_sample_interval", 250),
            (iterations,),
        ),
    }
    return _serialize_solver_response(
        values,
        solver_profile,
        mesh,
        gas,
        cfg,
        U,
        iterations,
        history,
        converged,
        stage,
        stage_index,
        stage_pass,
        initialization,
        metadata,
        settings,
        ambient_pressure,
        ambient_temperature,
        plume_enabled,
        runtime,
        run_id,
        progress_callback,
        stage_count=2,
    )


def dry_run_case1_validation(run_id: str = None) -> Dict[str, Any]:
    return solve_case1_validation(run_id=run_id, dry_run=True)


def solve_case1_validation(run_id: str = None, dry_run: bool = True) -> Dict[str, Any]:
    run_id = run_id or f"case1-validation-{uuid4().hex[:12]}"
    values = {
        "outletDiameter": 2.2,
        "diffuserLength": 2.0,
        "diffuserProfile": "Cosine",
        "inletTemperatureK": 300.0,
        "inletPressureBar": 6.461,
    }
    return _run_staged_solver_case(
        values,
        "cosine",
        646100.0,
        300.0,
        _case1_validation_settings(),
        run_id,
        dry_run=dry_run,
    )


def _run_staged_solver_case(
    values: Mapping[str, Any],
    solver_profile: str,
    p0: float,
    T0: float,
    settings: Mapping[str, Any],
    run_id: str,
    dry_run: bool = False,
    progress_callback: ProgressCallback = None,
) -> Dict[str, Any]:
    plume_enabled = bool(settings["plume_enabled"])
    plume_length = float(settings["plume_factor"]) * values["diffuserLength"] if plume_enabled else 0.0
    ambient_pressure = float(settings["p_amb"])
    ambient_temperature = float(settings["T_amb"])
    farfield_height = (
        max(values["outletDiameter"], 0.5 * values["outletDiameter"] + 0.12 * plume_length)
        if plume_enabled
        else 0.5 * values["outletDiameter"]
    )
    try:
        stages = _build_stage_plan(values, solver_profile, plume_enabled, run_id, settings)
        _report_progress(
            progress_callback,
            run_id,
            state="running",
            message="Planner completed.",
            stage="planning",
            stageIndex=None,
            stagePass=None,
            mesh=None,
            cfl=None,
            initialization=None,
            iteration=None,
            residual=None,
            targetResidual=float(settings["tol"]),
            converged=None,
            stageCount=len(stages),
        )
    except Exception as exc:
        logger.exception("[Backend][run=%s] V2 plume mesh planning failed", run_id)
        _report_progress(
            progress_callback,
            run_id,
            state="failed",
            message=f"V2 plume mesh planning failed: {exc}",
            stage="planning",
            stageIndex=None,
            stagePass=None,
            mesh=None,
            cfl=None,
            initialization=None,
            iteration=None,
            residual=None,
            targetResidual=float(settings["tol"]),
            converged=False,
        )
        return _build_planning_failure_response(
            values,
            solver_profile,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            settings,
            str(exc),
        )
    final_stage = stages[-1]
    nx_plume = int(final_stage["nx_plume"] if final_stage else settings["nx_plume"]) if plume_enabled else 0

    logger.info(
        "[Backend][run=%s] V2 solver inputs | profile=%s | D_inlet=%s | D_throat=%s | D_exit=%s | "
        "L_conv=%s | L_div=%s | p0=%s | T0=%s | nx=%s | ny=%s | order=%s | cfl=%s | "
        "max_iter=%s | tol=%s | wallLimit=%s | plumeEnabled=%s | nx_plume=%s | plume_factor=%s | p_amb=%s | T_amb=%s",
        run_id,
        solver_profile,
        settings["D_inlet"],
        settings["D_throat"],
        values["outletDiameter"],
        settings["L_conv"],
        values["diffuserLength"],
        p0,
        T0,
        final_stage["nx"] if final_stage else V2_NUMERICS["nx"],
        final_stage["ny"] if final_stage else V2_NUMERICS["ny"],
        settings["order"],
        final_stage["cfl"] if final_stage else V2_NUMERICS["cfl"],
        final_stage["max_iter"] if final_stage else V2_NUMERICS["max_iter"],
        final_stage.get("tol", settings["tol"]) if final_stage else settings["tol"],
        None,
        plume_enabled,
        nx_plume,
        settings["plume_factor"],
        ambient_pressure,
        ambient_temperature,
    )

    request_dir = _request_runtime_dir(run_id)
    checkpoint_path = request_dir / "case.npz"
    gas = v2.Gas("air", "tpg", None, R_override=None, T0_ref=T0)

    if dry_run:
        return _build_dry_run_response(
            values,
            solver_profile,
            p0,
            T0,
            settings,
            run_id,
            request_dir,
            stages,
            plume_enabled,
            plume_length,
            farfield_height,
            gas,
            ambient_pressure,
            ambient_temperature,
        )

    march_start = time.perf_counter()
    final_result = None
    finish_with_current_finite_state = False
    retained_snapshot = None
    coarse_transfer_metadata = {}
    stage_residual_history_samples = []
    visualization_threshold = float(settings.get("visualization_residual_threshold", 0.003))
    coarse_transfer_threshold = float(settings.get("coarse_to_fine_transfer_threshold", visualization_threshold))
    true_convergence_tolerance = float(settings.get("true_convergence_tolerance", settings["tol"]))
    fine_refinement_enabled = bool(settings.get("enable_fine_refinement", True))
    try:
        for stage_index, stage in enumerate(stages):
            previous_time_limit_iterations = None
            stage_pass = 0
            if stage_index == len(stages) - 1:
                stage_residual_history_samples = []
            while True:
                mesh, iso, cfg, th = _build_stage_context(
                    values,
                    solver_profile,
                    p0,
                    T0,
                    ambient_pressure,
                    ambient_temperature,
                    plume_enabled,
                    plume_length,
                    farfield_height,
                    gas,
                    stage,
                    settings,
                )
                try:
                    U, it0, res0, history, converged_from_checkpoint, initialization = _load_stage_initial_state(
                        checkpoint_path,
                        mesh,
                        gas,
                        cfg,
                        th,
                        stage_index,
                        run_id,
                        settings,
                    )
                except StageInitializationError as exc:
                    logger.error(
                        "[Backend][run=%s] V2 stage initialization failed | stage=%s | pass=%s | error=%s",
                        run_id,
                        stage["name"],
                        stage_pass,
                        exc,
                    )
                    _report_progress(
                        progress_callback,
                        run_id,
                        state="failed",
                        message=str(exc),
                        stage=stage["name"],
                        stageIndex=stage_index,
                        stagePass=stage_pass,
                        mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                        cfl=float(cfg["cfl"]),
                        initialization=None,
                        iteration=None,
                        residual=None,
                        targetResidual=float(cfg["tol"]),
                        converged=False,
                        stageCount=len(stages),
                    )
                    return _build_solver_failure_response(
                        values,
                        solver_profile,
                        mesh,
                        ambient_pressure,
                        ambient_temperature,
                        plume_enabled,
                        settings,
                        message=str(exc),
                        error_type="StageInitializationFailure",
                    )

                stage_start = time.perf_counter()
                iterations = it0
                converged = converged_from_checkpoint
                _report_progress(
                    progress_callback,
                    run_id,
                    state="running",
                    message=f"Running {stage['name']}.",
                    stage=stage["name"],
                    stageIndex=stage_index,
                    stagePass=stage_pass,
                    mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                    cfl=float(cfg["cfl"]),
                    initialization=initialization,
                    iteration=int(it0),
                    residual=float(history[-1][1]) if history else None,
                    targetResidual=float(cfg["tol"]),
                    converged=bool(converged),
                    stageCount=len(stages),
                )
                if not converged:
                    stage_best_residual = math.inf
                    stage_best_iteration = None
                    if history:
                        for hist_iteration, hist_residual in history:
                            if np.isfinite(hist_residual) and hist_residual < stage_best_residual:
                                stage_best_residual = float(hist_residual)
                                stage_best_iteration = int(hist_iteration)

                    def state_observer(iteration, relative_residual, current_U):
                        nonlocal retained_snapshot, stage_best_residual, stage_best_iteration
                        if not settings.get("allow_finite_nonconverged_visualization", False):
                            return
                        if not np.isfinite(relative_residual):
                            return

                        if relative_residual < stage_best_residual:
                            stage_best_residual = float(relative_residual)
                            stage_best_iteration = int(iteration)

                        if stage_index >= 2 and stage_index == len(stages) - 1 and iteration % 250 == 0:
                            stage_residual_history_samples.append(
                                {
                                    "iteration": int(iteration),
                                    "relativeResidual": float(relative_residual),
                                    "bestResidual": (
                                        None if not np.isfinite(stage_best_residual) else float(stage_best_residual)
                                    ),
                                    "bestIteration": stage_best_iteration,
                                    "elapsedSeconds": float(time.perf_counter() - stage_start),
                                }
                            )
                            if len(stage_residual_history_samples) > STAGE_RESIDUAL_HISTORY_SAMPLE_LIMIT:
                                del stage_residual_history_samples[
                                    : len(stage_residual_history_samples) - STAGE_RESIDUAL_HISTORY_SAMPLE_LIMIT
                                ]
                            _report_progress(
                                progress_callback,
                                run_id,
                                state="running",
                                message=(
                                    f"{stage['name']} progress: iter {int(iteration)} "
                                    f"rel={float(relative_residual):.3e}"
                                ),
                                stage=stage["name"],
                                stageIndex=stage_index,
                                stagePass=stage_pass,
                                mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                                cfl=float(cfg["cfl"]),
                                initialization=initialization,
                                iteration=int(iteration),
                                residual=float(relative_residual),
                                targetResidual=float(cfg["tol"]),
                                converged=False,
                                stageBestResidual=(
                                    None if not np.isfinite(stage_best_residual) else float(stage_best_residual)
                                ),
                                stageBestIteration=stage_best_iteration,
                                stageElapsedSeconds=float(time.perf_counter() - stage_start),
                                visualizationResidualThreshold=visualization_threshold,
                                stageResidualHistorySamples=list(stage_residual_history_samples),
                                _throttle=True,
                            )

                        if not np.all(np.isfinite(current_U)):
                            return

                        is_coarse_transfer = (
                            fine_refinement_enabled
                            and stage_index == 1
                            and relative_residual <= coarse_transfer_threshold
                            and relative_residual > true_convergence_tolerance
                        )
                        is_visualization_acceptance = (
                            stage_index == len(stages) - 1
                            and relative_residual <= visualization_threshold
                            and relative_residual > true_convergence_tolerance
                        )
                        if not is_coarse_transfer and not is_visualization_acceptance:
                            return

                        retained_snapshot = {
                            "U": np.array(current_U, copy=True),
                            "mesh": mesh,
                            "cfg": dict(cfg),
                            "iteration": int(iteration),
                            "relativeResidual": float(relative_residual),
                            "reason": "coarse-transfer" if is_coarse_transfer else "visualization-acceptance",
                            "stage": stage["name"],
                            "stageObject": dict(stage),
                            "stageIndex": int(stage_index),
                            "stagePass": int(stage_pass),
                            "nx": int(mesh.nx_noz),
                            "ny": int(mesh.ny),
                            "npl": int(mesh.nx_plume),
                            "initialization": initialization,
                        }
                        raise _InteractiveStageStop

                    try:
                        U, iterations, res0, history, converged = v2.march(
                            U,
                            mesh,
                            gas,
                            cfg,
                            it0,
                            res0,
                            history,
                            stage["wall_limit"],
                            state_observer,
                        )
                    except _InteractiveStageStop:
                        if retained_snapshot is None:
                            raise
                        U = retained_snapshot["U"]
                        iterations = retained_snapshot["iteration"]
                        res0 = res0 if res0 >= 0 else 1.0
                        history = list(history or [])
                        history.append((iterations, retained_snapshot["relativeResidual"]))
                        converged = False
                stage_runtime = time.perf_counter() - stage_start
                residual = float(history[-1][1]) if history else 1.0
                interactive_stop_reason = (
                    retained_snapshot["reason"]
                    if retained_snapshot is not None
                    and retained_snapshot["stageIndex"] == stage_index
                    and retained_snapshot["stagePass"] == stage_pass
                    and retained_snapshot["iteration"] == iterations
                    else None
                )
                stopped_by_time_limit = bool(
                    not converged
                    and stage["wall_limit"] is not None
                    and iterations < cfg["max_iter"]
                    and interactive_stop_reason is None
                )
                try:
                    _save_stage_checkpoint(checkpoint_path, U, iterations, res0, history, converged)
                except StageCheckpointError as exc:
                    logger.error(
                        "[Backend][run=%s] V2 stage checkpoint save failed | stage=%s | pass=%s | error=%s",
                        run_id,
                        stage["name"],
                        stage_pass,
                        exc,
                    )
                    _report_progress(
                        progress_callback,
                        run_id,
                        state="failed",
                        message=str(exc),
                        stage=stage["name"],
                        stageIndex=stage_index,
                        stagePass=stage_pass,
                        mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                        cfl=float(cfg["cfl"]),
                        initialization=initialization,
                        iteration=int(iterations),
                        residual=residual,
                        targetResidual=float(cfg["tol"]),
                        converged=bool(converged),
                        stageCount=len(stages),
                    )
                    return _build_solver_failure_response(
                        values,
                        solver_profile,
                        mesh,
                        ambient_pressure,
                        ambient_temperature,
                        plume_enabled,
                        settings,
                        message=str(exc),
                        error_type="StageCheckpointFailure",
                    )

                logger.info(
                    "[Backend][run=%s] V2 stage result | stage=%s | pass=%s | nx=%s | ny=%s | npl=%s | cfl=%s | initialization=%s | iterations=%s | residual=%s | converged=%s | timeLimitStop=%s | runtime=%.2f s | checkpointPath=%s",
                    run_id,
                    stage["name"],
                    stage_pass,
                    mesh.nx_noz,
                    mesh.ny,
                    mesh.nx_plume,
                    cfg["cfl"],
                    initialization,
                    iterations,
                    residual,
                    converged,
                    stopped_by_time_limit,
                    stage_runtime,
                    checkpoint_path,
                )
                _report_progress(
                    progress_callback,
                    run_id,
                    state="running",
                    message=(
                        f"{stage['name']} reached wall-clock limit."
                        if stopped_by_time_limit
                        else f"{stage['name']} completed pass."
                    ),
                    stage=stage["name"],
                    stageIndex=stage_index,
                    stagePass=stage_pass,
                    mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                    cfl=float(cfg["cfl"]),
                    initialization=initialization,
                    iteration=int(iterations),
                    residual=residual,
                    targetResidual=float(cfg["tol"]),
                    converged=bool(converged),
                    timeLimitStop=stopped_by_time_limit,
                    stageRuntimeSeconds=stage_runtime,
                    stageCount=len(stages),
                    residualHistorySamples=_residual_history_samples(
                        history,
                        settings.get("residual_sample_interval", 250),
                        (iterations, 400 if stage_index == 0 else None),
                    ),
                    stageResidualHistorySamples=(
                        list(stage_residual_history_samples)
                        if stage_index == len(stages) - 1
                        else None
                    ),
                    coarseTransferThreshold=coarse_transfer_threshold,
                    visualizationResidualThreshold=visualization_threshold,
                    interactiveStopReason=interactive_stop_reason,
                )
                final_result = (
                    mesh,
                    cfg,
                    U,
                    iterations,
                    res0,
                    history,
                    converged,
                    stage,
                    stage_index,
                    stage_pass,
                    initialization,
                    dict(coarse_transfer_metadata),
                )

                if converged or stage_index == 0:
                    if stage_index == 1 and converged:
                        coarse_transfer_metadata = {
                            "coarseTransferThreshold": coarse_transfer_threshold,
                            "coarseTransferIteration": int(iterations),
                            "coarseTransferResidual": residual,
                            "stage1Converged": True,
                        }
                        _log_cee_stage_field_summary(
                            run_id,
                            stage["name"],
                            iterations,
                            residual,
                            converged,
                            mesh,
                            gas,
                            cfg,
                            U,
                        )
                    break
                if interactive_stop_reason == "coarse-transfer":
                    coarse_transfer_metadata = {
                        "coarseTransferThreshold": coarse_transfer_threshold,
                        "coarseTransferIteration": int(iterations),
                        "coarseTransferResidual": residual,
                        "stage1Converged": False,
                    }
                    logger.info(
                        "[Backend][run=%s] V2 coarse stage ready for transfer | stage=%s | pass=%s | iterations=%s | residual=%s | threshold=%s | trueTol=%s",
                        run_id,
                        stage["name"],
                        stage_pass,
                        iterations,
                        residual,
                        coarse_transfer_threshold,
                        true_convergence_tolerance,
                    )
                    _log_cee_stage_field_summary(
                        run_id,
                        stage["name"],
                        iterations,
                        residual,
                        converged,
                        mesh,
                        gas,
                        cfg,
                        U,
                    )
                    _report_progress(
                        progress_callback,
                        run_id,
                        state="running",
                        message=f"{stage['name']} reached the coarse-to-fine transfer threshold.",
                        stage=stage["name"],
                        stageIndex=stage_index,
                        stagePass=stage_pass,
                        mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
                        cfl=float(cfg["cfl"]),
                        initialization=initialization,
                        iteration=int(iterations),
                        residual=residual,
                        targetResidual=float(cfg["tol"]),
                        converged=False,
                        coarseTransferThreshold=coarse_transfer_threshold,
                        coarseTransferIteration=int(iterations),
                        coarseTransferResidual=residual,
                        stage1Converged=False,
                        stageCount=len(stages),
                    )
                    break
                if interactive_stop_reason == "visualization-acceptance":
                    logger.info(
                        "[Backend][run=%s] V2 interactive visualization state accepted | stage=%s | pass=%s | iterations=%s | residual=%s | threshold=%s | trueTol=%s",
                        run_id,
                        stage["name"],
                        stage_pass,
                        iterations,
                        residual,
                        visualization_threshold,
                        true_convergence_tolerance,
                    )
                    final_result = (
                        retained_snapshot["mesh"],
                        retained_snapshot["cfg"],
                        retained_snapshot["U"],
                        retained_snapshot["iteration"],
                        res0,
                        history,
                        False,
                        retained_snapshot["stageObject"],
                        retained_snapshot["stageIndex"],
                        retained_snapshot["stagePass"],
                        retained_snapshot["initialization"],
                        {
                            **coarse_transfer_metadata,
                            "finiteNonConvergedVisualization": True,
                            "visualizationResidualThreshold": visualization_threshold,
                            "visualizationBestResidual": retained_snapshot["relativeResidual"],
                            "visualizationBestIteration": retained_snapshot["iteration"],
                            "visualizationStage": retained_snapshot["stage"],
                            "visualizationStageIndex": retained_snapshot["stageIndex"],
                            "visualizationStagePass": retained_snapshot["stagePass"],
                            "visualizationNx": retained_snapshot["nx"],
                            "visualizationNy": retained_snapshot["ny"],
                            "visualizationNpl": retained_snapshot["npl"],
                            "stageResidualHistorySamples": list(stage_residual_history_samples),
                        },
                    )
                    finish_with_current_finite_state = True
                    break
                if stopped_by_time_limit:
                    if (
                        previous_time_limit_iterations is not None
                        and iterations <= previous_time_limit_iterations
                    ):
                        return _build_solver_failure_response(
                            values,
                            solver_profile,
                            mesh,
                            ambient_pressure,
                            ambient_temperature,
                            plume_enabled,
                            settings,
                            message=(
                                f"V2 stage '{stage['name']}' reached the wall-clock limit "
                                "without advancing iterations from the previous pass."
                            ),
                            error_type="StageTimeLimitNoProgress",
                        )
                    previous_time_limit_iterations = iterations
                    stage_pass += 1
                    continue

                if stage_index == len(stages) - 1:
                    _log_cee_stage_field_summary(
                        run_id,
                        stage["name"],
                        iterations,
                        residual,
                        converged,
                        mesh,
                        gas,
                        cfg,
                        U,
                    )
                return _build_solver_failure_response(
                    values,
                    solver_profile,
                    mesh,
                    ambient_pressure,
                    ambient_temperature,
                    plume_enabled,
                    settings,
                    message=(
                        f"V2 stage '{stage['name']}' reached max_iter without convergence "
                        "before the staged solve could advance."
                    ),
                    error_type="StageMaxIteration",
                )
            if finish_with_current_finite_state:
                break
    except SystemExit as exc:
        runtime = time.perf_counter() - march_start
        exit_code = exc.code if isinstance(exc.code, int) else None
        logger.exception(
            "[Backend][run=%s] V2 solver numerical failure | exitCode=%s | runtime=%.2f s",
            run_id,
            exit_code,
            runtime,
        )
        _report_progress(
            progress_callback,
            run_id,
            state="failed",
            message="V2 solver stopped because the numerical solution became non-finite.",
            stage=None,
            stageIndex=None,
            stagePass=None,
            mesh=None,
            cfl=None,
            initialization=None,
            iteration=None,
            residual=None,
            targetResidual=float(settings["tol"]),
            converged=False,
        )
        failure_mesh = final_result[0] if final_result else _build_failure_mesh(
            values,
            solver_profile,
            plume_enabled,
            plume_length,
            farfield_height,
            final_stage,
            settings,
        )
        return _build_solver_failure_response(
            values,
            solver_profile,
            failure_mesh,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            settings,
            message=(
                "V2 solver stopped because the numerical solution became non-finite. "
                "No CFD points were produced for this case."
            ),
            error_type="NumericalFailure",
            exit_code=exit_code,
        )
    runtime = time.perf_counter() - march_start
    (
        mesh,
        cfg,
        U,
        iterations,
        res0,
        history,
        converged,
        result_stage,
        result_stage_index,
        result_stage_pass,
        initialization,
        result_metadata,
    ) = final_result
    result_metadata = dict(result_metadata or {})
    try:
        _validate_state_matches_mesh(U, mesh, result_stage["name"])
    except SolverSerializationError as exc:
        logger.error("[Backend][run=%s] V2 serialization consistency failure | %s", run_id, exc)
        return _build_solver_failure_response(
            values,
            solver_profile,
            mesh,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            settings,
            message=str(exc),
            error_type="InternalConsistencyError",
        )
    if result_stage_index == len(stages) - 1:
        _log_cee_stage_field_summary(
            run_id,
            result_stage["name"],
            iterations,
            final_residual if "final_residual" in locals() else (
                result_metadata.get("visualizationBestResidual", float(history[-1][1]) if history else 1.0)
            ),
            converged,
            mesh,
            gas,
            cfg,
            U,
        )
    W = gas.cons_to_prim(U)
    fields = v2.derived_fields(mesh, gas, cfg, W)

    _validate_fields(mesh, fields)
    nozzle_columns = ~mesh.plume_cols if mesh.nx_plume > 0 else np.ones(mesh.nx, dtype=bool)
    plume_columns = mesh.plume_cols if mesh.nx_plume > 0 else np.zeros(mesh.nx, dtype=bool)
    points = _build_unity_points(mesh, fields, nozzle_columns)
    plume_points = _build_unity_points(mesh, fields, plume_columns)
    cee_mesh = _build_cee_mesh_block(mesh, fields)
    summary = _build_summary(fields, nozzle_columns)

    final_residual = float(
        result_metadata.get(
            "visualizationBestResidual",
            float(history[-1][1]) if history else 1.0,
        )
    )
    residual_extra_iterations = [iterations]
    if "passEndIteration" in result_metadata:
        residual_extra_iterations.append(result_metadata["passEndIteration"])
    logger.info(
        "[Backend][run=%s] V2 solver result | initialization=%s | wallLimit=%s | converged=%s | iterations=%s | residual=%s | runtime=%.2f s | points=%s | plumePoints=%s",
        run_id,
        initialization,
        None,
        converged,
        iterations,
        final_residual,
        runtime,
        len(points),
        len(plume_points),
    )
    _report_progress(
        progress_callback,
        run_id,
        state="complete",
        message="Solver completed.",
        stage="complete",
        stageIndex=None,
        stagePass=None,
        mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
        cfl=float(cfg["cfl"]),
        initialization=initialization,
        iteration=int(iterations),
        residual=final_residual,
        targetResidual=float(cfg["tol"]),
        converged=bool(converged),
        finiteNonConvergedVisualization=bool(
            result_metadata.get(
                "finiteNonConvergedVisualization",
                not converged and settings.get("allow_finite_nonconverged_visualization", False),
            )
        ),
        visualizationResidualThreshold=result_metadata.get("visualizationResidualThreshold"),
        visualizationBestResidual=result_metadata.get("visualizationBestResidual"),
        visualizationBestIteration=result_metadata.get("visualizationBestIteration"),
        stageResidualHistorySamples=result_metadata.get(
            "stageResidualHistorySamples",
            list(stage_residual_history_samples) if result_stage_index == len(stages) - 1 else None,
        ),
        coarseTransferThreshold=result_metadata.get("coarseTransferThreshold", coarse_transfer_threshold),
        coarseTransferIteration=result_metadata.get("coarseTransferIteration"),
        coarseTransferResidual=result_metadata.get("coarseTransferResidual"),
        stage1Converged=result_metadata.get("stage1Converged"),
        passEndIteration=result_metadata.get("passEndIteration"),
        passEndResidual=result_metadata.get("passEndResidual"),
        residualHistorySamples=_residual_history_samples(
            history,
            settings.get("residual_sample_interval", 250),
            residual_extra_iterations,
        ),
        stageCount=len(stages),
    )
    return {
        "success": True,
        "metadata": {
            "solver": "v2",
            "profile": values["diffuserProfile"],
            "solverProfile": solver_profile,
            "nx": int(np.count_nonzero(nozzle_columns)),
            "ny": int(mesh.ny),
            "nxTotal": int(mesh.nx),
            "nxNozzle": int(mesh.nx_noz),
            "nxPlume": int(mesh.nx_plume),
            "totalCells": int(mesh.n_cells),
            "nozzlePointCount": int(len(points)),
            "plumePointCount": int(len(plume_points)),
            "plumeEnabled": bool(plume_enabled),
            "plumeFactor": float(settings["plume_factor"]),
            "plumeLength": float(mesh.Lp),
            "plumeXMin": _column_min(mesh.xc, plume_columns),
            "plumeXMax": _column_max(mesh.xc, plume_columns),
            "lipIndex": int(mesh.lip),
            "ambientPressurePa": ambient_pressure,
            "ambientTemperatureK": ambient_temperature,
            "iterations": int(iterations),
            "converged": bool(converged),
            "relativeResidual": final_residual,
            "visualizationStage": result_metadata.get("visualizationStage", result_stage["name"]),
            "visualizationStageIndex": int(result_metadata.get("visualizationStageIndex", result_stage_index)),
            "visualizationStagePass": int(result_metadata.get("visualizationStagePass", result_stage_pass)),
            "finiteNonConvergedVisualization": bool(
                result_metadata.get(
                    "finiteNonConvergedVisualization",
                    not converged and settings.get("allow_finite_nonconverged_visualization", False),
                )
            ),
            "trueConvergenceTolerance": true_convergence_tolerance,
            "visualizationResidualThreshold": result_metadata.get("visualizationResidualThreshold"),
            "visualizationBestResidual": result_metadata.get("visualizationBestResidual"),
            "visualizationBestIteration": result_metadata.get("visualizationBestIteration"),
            "visualizationNx": result_metadata.get("visualizationNx"),
            "visualizationNy": result_metadata.get("visualizationNy"),
            "visualizationNpl": result_metadata.get("visualizationNpl"),
            "stageResidualHistorySamples": result_metadata.get(
                "stageResidualHistorySamples",
                list(stage_residual_history_samples) if result_stage_index == len(stages) - 1 else None,
            ),
            "coarseTransferThreshold": result_metadata.get("coarseTransferThreshold", coarse_transfer_threshold),
            "coarseTransferIteration": result_metadata.get("coarseTransferIteration"),
            "coarseTransferResidual": result_metadata.get("coarseTransferResidual"),
            "stage1Converged": result_metadata.get("stage1Converged"),
            "passEndIteration": result_metadata.get("passEndIteration"),
            "passEndResidual": result_metadata.get("passEndResidual"),
            "residualSampleInterval": int(settings.get("residual_sample_interval", 250)),
            "residualHistorySamples": _residual_history_samples(
                history,
                settings.get("residual_sample_interval", 250),
                residual_extra_iterations,
            ),
            "pressureUnit": "Pa",
            "temperatureUnit": "K",
            "densityUnit": "kg/m3",
            "velocityUnit": "m/s",
            "inletPressureType": "stagnation",
            "inletTemperatureType": "stagnation",
            "inletBoundaryCondition": "V2 characteristic stagnation inlet from p0/T0",
        },
        "input": values,
        "fixed": {
            "inletDiameter": settings["D_inlet"],
            "throatDiameter": settings["D_throat"],
            "convergingLength": settings["L_conv"],
            "meshCluster": settings["cluster"],
            "order": cfg["order"],
            "cfl": cfg["cfl"],
            "maxIterations": cfg["max_iter"],
            "tolerance": cfg["tol"],
        },
        "summary": summary,
        "ceeMesh": cee_mesh,
        "points": points,
        "plumePoints": plume_points,
    }


def _production_case_settings() -> Dict[str, Any]:
    cee_geom = v2.DEFAULT_GEOM
    fixed_geometry = {key: float(cee_geom[key]) for key in CEE_FIXED_GEOMETRY_KEYS}
    return {
        **fixed_geometry,
        "axisym": True,
        "plume_enabled": bool(V2_PLUME["plume_enabled"]),
        "nx_plume": int(V2_PLUME["nx_plume"]),
        "plume_factor": float(V2_PLUME["plume_factor"]),
        "p_amb": float(V2_PLUME["p_amb"]),
        "T_amb": float(V2_PLUME["T_amb"]),
        "order": int(V2_NUMERICS["order"]),
        "tol": float(V2_STAGED_PLUME_COMMON["tol"] if V2_PLUME["plume_enabled"] else V2_NUMERICS["tol"]),
        "irs_eps": float(V2_NUMERICS["irs_eps"]),
        "irs_passes": int(V2_NUMERICS["irs_passes"]),
        "log_every": int(V2_STAGED_PLUME_COMMON["log_every"] if V2_PLUME["plume_enabled"] else V2_NUMERICS["log_every"]),
        "cluster": float(cee_geom["cluster"]),
        "cluster_mode": V2_NUMERICS["cluster_mode"],
        "shock_sp_min": float(V2_STAGED_PLUME_COMMON["shock_sp_min"] if V2_PLUME["plume_enabled"] else 0.05),
        "plume_initial_state": str(V2_STAGED_PLUME_COMMON.get("plume_initial_state", "cee-default")),
        "allow_finite_nonconverged_visualization": bool(
            V2_STAGED_PLUME_COMMON.get("allow_finite_nonconverged_visualization", False)
        ),
        "enable_fine_refinement": bool(V2_STAGED_PLUME_COMMON.get("enable_fine_refinement", True)),
        "visualization_residual_threshold": float(
            V2_STAGED_PLUME_COMMON.get("visualization_residual_threshold", 0.003)
        ),
        "true_convergence_tolerance": float(
            V2_STAGED_PLUME_COMMON.get("true_convergence_tolerance", V2_STAGED_PLUME_COMMON["tol"])
        ),
        "residual_sample_interval": int(V2_STAGED_PLUME_COMMON.get("residual_sample_interval", 250)),
        "planner": dict(V2_STAGED_PLUME_PLANNER),
        "stage_controls": dict(V2_STAGED_PLUME_STAGE_CONTROLS),
        "se_n": float(SUPER_ELLIPSE["se_n"]),
        "se_p": float(SUPER_ELLIPSE["se_p"]),
        "se_trunc": float(SUPER_ELLIPSE["se_trunc"]),
    }


def _case1_validation_settings() -> Dict[str, Any]:
    settings = _production_case_settings()
    case1_stage_controls = {}
    for key, controls in V2_STAGED_PLUME_STAGE_CONTROLS.items():
        case1_stage_controls[key] = {**controls, "tol": 1.0e-5}
    settings.update(
        {
            "D_inlet": 2.4,
            "D_throat": 1.2,
            "L_conv": 1.0,
            "axisym": False,
            "plume_enabled": True,
            "plume_factor": 5.0,
            "p_amb": 101325.0,
            "T_amb": 300.0,
            "cluster": 1.6,
            "cluster_mode": "throat",
            "order": 1,
            "tol": 1.0e-5,
            "shock_sp_min": 0.035,
            "plume_initial_state": "cee-default",
            "allow_finite_nonconverged_visualization": False,
            "enable_fine_refinement": True,
            "planner": {
                **dict(V2_STAGED_PLUME_PLANNER),
                "dx_plume_max": 0.23,
                "interactive_enabled": False,
            },
            "stage_controls": case1_stage_controls,
        }
    )
    return settings


def _request_runtime_dir(run_id: str) -> Path:
    safe_run_id = "".join(ch for ch in str(run_id) if ch.isalnum() or ch in ("-", "_")) or "run"
    path = RUNTIME_RUN_ROOT / safe_run_id
    path.mkdir(parents=True, exist_ok=True)
    return path


def _build_dry_run_response(
    values: Mapping[str, Any],
    solver_profile: str,
    p0: float,
    T0: float,
    settings: Mapping[str, Any],
    run_id: str,
    request_dir: Path,
    stages,
    plume_enabled: bool,
    plume_length: float,
    farfield_height: float,
    gas,
    ambient_pressure: float,
    ambient_temperature: float,
) -> Dict[str, Any]:
    stage_reports = []
    previous_shape = None
    for stage_index, stage in enumerate(stages):
        mesh, iso, cfg, th = _build_stage_context(
            values,
            solver_profile,
            p0,
            T0,
            ambient_pressure,
            ambient_temperature,
            plume_enabled,
            plume_length,
            farfield_height,
            gas,
            stage,
            settings,
        )
        state_shape = (4, mesh.ny, mesh.nx)
        if stage_index == 0:
            initialization = (
                "cold-ambient-plume"
                if mesh.nx_plume > 0 and settings.get("plume_initial_state") == "ambient"
                else "cold"
            )
        elif previous_shape == state_shape:
            initialization = "same-shape-restart"
        else:
            initialization = "cee-interpolate-state"
        dx_throat = float(np.min(np.diff(mesh.xn[: mesh.nx_noz + 1])))
        jet_rows = mesh.ny * (0.5 * values["outletDiameter"]) / farfield_height if farfield_height > 0 else None
        stage_reports.append(
            {
                "index": stage_index,
                "name": stage["name"],
                "initialization": initialization,
                "nx": int(mesh.nx_noz),
                "ny": int(mesh.ny),
                "npl": int(mesh.nx_plume),
                "nxTotal": int(mesh.nx),
                "totalCells": int(mesh.n_cells),
                "stateShape": state_shape,
                "cfl": float(cfg["cfl"]),
                "maxIter": int(cfg["max_iter"]),
                "tol": float(cfg["tol"]),
                "wallLimit": stage["wall_limit"],
                "plumeGrowth": None if mesh.plume_growth is None else float(mesh.plume_growth),
                "jetCoreRows": None if jet_rows is None else float(jet_rows),
                "dxThroat": dx_throat,
                "dxLip": None if mesh.plume_dx_first is None else float(mesh.plume_dx_first),
            }
        )
        previous_shape = state_shape

    return {
        "success": True,
        "dryRun": True,
        "runId": run_id,
        "requestRuntimeDirectory": str(request_dir),
        "case": {
            "profile": solver_profile,
            "axisym": bool(settings["axisym"]),
            "D_inlet": float(settings["D_inlet"]),
            "D_throat": float(settings["D_throat"]),
            "D_exit": float(values["outletDiameter"]),
            "L_conv": float(settings["L_conv"]),
            "L_div": float(values["diffuserLength"]),
            "p0": float(p0),
            "T0": float(T0),
            "p_amb": float(settings["p_amb"]),
            "T_amb": float(settings["T_amb"]),
            "plume_enabled": bool(plume_enabled),
            "plume_factor": float(settings["plume_factor"]),
            "cluster": float(settings["cluster"]),
            "cluster_mode": settings["cluster_mode"],
            "order": int(settings["order"]),
            "tol": float(settings["tol"]),
            "shock_sp_min": float(settings["shock_sp_min"]),
            "dx_plume_max": float(
                settings["planner"]["dx_plume_max"]
                if settings["planner"]["dx_plume_max"] is not None
                else 0.25 * values["outletDiameter"]
            ),
        },
        "stages": stage_reports,
        "productionDefaultsUnchanged": {
            "D_inlet": v2.DEFAULT_GEOM["D_inlet"],
            "D_throat": v2.DEFAULT_GEOM["D_throat"],
            "L_conv": v2.DEFAULT_GEOM["L_conv"],
            "unityRanges": dict(UNITY_RANGES),
            "axisym": True,
        },
        "sharedImplementation": "_run_staged_solver_case",
    }


def _build_stage_plan(
    values: Mapping[str, Any],
    solver_profile: str,
    plume_enabled: bool,
    run_id: str,
    settings: Mapping[str, Any],
):
    if not plume_enabled:
        return [
            {
                "name": "single-nozzle-only",
                "nx": V2_NUMERICS["nx"],
                "ny": V2_NUMERICS["ny"],
                "nx_plume": 0,
                "cfl": V2_NUMERICS["cfl"],
                "max_iter": V2_NUMERICS["max_iter"],
                "wall_limit": None,
            }
        ]

    planner_geometry = _build_planner_geometry(values, solver_profile, settings)
    planner_levels = _plan_plume_mesh_levels(planner_geometry, settings)
    if not planner_levels:
        raise RuntimeError("CEE plume mesh planner did not produce any valid mesh levels.")

    stages = []
    coarse_nx, coarse_ny, coarse_npl, coarse_mesh = planner_levels[0]
    stage0 = settings["stage_controls"]["stage0"]
    stages.append(
        _stage_from_level("stage0-transient-knockdown", coarse_nx, coarse_ny, coarse_npl, stage0)
    )
    coarse_restart = settings["stage_controls"]["coarse_restart"]
    coarse_restart_stage = _stage_from_level("stage1-coarse-restart", coarse_nx, coarse_ny, coarse_npl, coarse_restart)
    stages.append(coarse_restart_stage)

    if settings["planner"].get("interactive_enabled", False) and not settings.get("enable_fine_refinement", True):
        logger.info(
            "[Backend][run=%s] Interactive fine refinement disabled; normal solve will serialize Stage 1 coarse state.",
            run_id,
        )
        return stages

    for index, (nx, ny, npl, _) in enumerate(planner_levels[1:], start=2):
        control_key = "final" if index == len(planner_levels) else "refined"
        controls = settings["stage_controls"][control_key]
        if settings["planner"].get("interactive_enabled", False):
            stage_name = "stage{0}-{1}-convergence".format(
                index,
                "fine" if control_key == "final" else "medium",
            )
        else:
            stage_name = "stage{0}-{1}".format(
                index,
                "final-refined" if control_key == "final" else "refined",
            )
        stages.append(_stage_from_level(stage_name, nx, ny, npl, controls))

    logger.info(
        "[Backend][run=%s] CEE plume mesh planner | levels=%s | jetRows=%s | ratio=%s | growthMax=%s | dxPlumeMax=%s",
        run_id,
        len(planner_levels),
        settings["planner"]["jet_rows"],
        settings["planner"]["refinement_ratio"],
        settings["planner"]["growth_max"],
        planner_geometry["dx_plume_max"],
    )
    for index, (nx, ny, npl, mesh) in enumerate(planner_levels):
        jet_rows = ny * planner_geometry["h_e"] / planner_geometry["Hmax"]
        dx_throat = float(np.min(np.diff(mesh.xn[: nx + 1])))
        logger.info(
            "[Backend][run=%s] CEE plume mesh level | level=%s | nx=%s | ny=%s | npl=%s | totalCells=%s | plumeGrowth=%s | jetCoreRows=%.3f | dxThroat=%s | dxLip=%s",
            run_id,
            index,
            nx,
            ny,
            npl,
            mesh.n_cells,
            mesh.plume_growth,
            jet_rows,
            dx_throat,
            mesh.plume_dx_first,
        )

    return stages


def _build_planner_geometry(
    values: Mapping[str, Any],
    solver_profile: str,
    settings: Mapping[str, Any],
) -> Dict[str, Any]:
    plume_length = float(settings["plume_factor"]) * values["diffuserLength"]
    farfield_height = max(values["outletDiameter"], 0.5 * values["outletDiameter"] + 0.12 * plume_length)
    dx_plume_max = settings["planner"]["dx_plume_max"]
    return {
        "Lc": settings["L_conv"],
        "Ld": values["diffuserLength"],
        "Lp": plume_length,
        "h_in": 0.5 * settings["D_inlet"],
        "h_t": 0.5 * settings["D_throat"],
        "h_e": 0.5 * values["outletDiameter"],
        "Hmax": farfield_height,
        "profile": solver_profile,
        "cluster": settings["cluster"],
        "cluster_mode": settings["cluster_mode"],
        "axisym": settings["axisym"],
        "se_n": settings["se_n"],
        "se_p": settings["se_p"],
        "se_trunc": settings["se_trunc"],
        "dx_plume_max": dx_plume_max if dx_plume_max is not None else 0.25 * values["outletDiameter"],
    }


def _plan_plume_mesh_levels(planner_geometry: Mapping[str, Any], settings: Mapping[str, Any]):
    if settings["planner"].get("interactive_enabled", False):
        return _plan_interactive_plume_mesh_levels(planner_geometry, settings)

    ny_f = int(math.ceil(settings["planner"]["jet_rows"] * planner_geometry["Hmax"] / planner_geometry["h_e"]))
    nx_f = plume_mesh_planner.nx_for_lip_isotropy(ny_f, planner_geometry)

    ratio = float(settings["planner"]["refinement_ratio"])
    levels = []
    nx, ny = nx_f, ny_f
    for _ in range(int(settings["planner"]["levels"])):
        levels.append((nx, ny))
        nx = max(24, int(round(nx / ratio)))
        ny = max(12, int(round(ny / ratio)))
    levels.reverse()

    planned = []
    for nx, ny in levels:
        npl = plume_mesh_planner.solve_npl(
            nx,
            ny,
            planner_geometry,
            growth_max=float(settings["planner"]["growth_max"]),
        )
        if npl is None:
            raise RuntimeError(
                "CEE plume mesh planner could not find npl under growth "
                f"{settings['planner']['growth_max']} for nx={nx}, ny={ny}."
            )
        mesh = plume_mesh_planner.build(nx, ny, npl, planner_geometry)
        if mesh.plume_growth is None or mesh.plume_growth > settings["planner"]["growth_max"]:
            raise RuntimeError(
                "CEE plume mesh planner produced invalid plume growth "
                f"{mesh.plume_growth} for nx={nx}, ny={ny}, npl={npl}."
            )
        planned.append((nx, ny, npl, mesh))
    return planned


def _plan_interactive_plume_mesh_levels(planner_geometry: Mapping[str, Any], settings: Mapping[str, Any]):
    planner = settings["planner"]
    targets = [
        (
            int(planner["interactive_coarse_total_cells"]),
            float(planner["interactive_coarse_jet_rows"]),
        )
    ]
    if planner.get("interactive_medium_total_cells") is not None:
        targets.append(
            (
                int(planner["interactive_medium_total_cells"]),
                float(planner["interactive_medium_jet_rows"]),
            )
        )
    targets.append(
        (
            int(planner["interactive_fine_total_cells"]),
            float(planner["interactive_fine_jet_rows"]),
        )
    )

    planned = []
    for budget, jet_rows in targets:
        planned.append(_plan_interactive_budget_level(planner_geometry, settings, budget, jet_rows))

    if planned[0][0] == planned[-1][0] and planned[0][1] == planned[-1][1] and planned[0][2] == planned[-1][2]:
        raise RuntimeError(
            "Interactive plume mesh planner produced identical coarse and fine meshes; "
            "increase the fine budget or reduce the coarse budget."
        )
    return planned


def _plan_interactive_budget_level(
    planner_geometry: Mapping[str, Any],
    settings: Mapping[str, Any],
    budget: int,
    jet_rows: float,
):
    ny = int(math.ceil(jet_rows * planner_geometry["Hmax"] / planner_geometry["h_e"]))
    candidate = _max_budgeted_mesh_for_ny(planner_geometry, settings, budget, ny)
    if candidate is None:
        raise RuntimeError(
            f"Interactive plume mesh planner could not find a mesh under {budget} cells "
            f"with target jet rows {jet_rows}."
        )

    nx, npl, mesh = candidate
    if mesh.n_cells > budget:
        raise RuntimeError(
            f"Interactive plume mesh planner selected {mesh.n_cells} cells, exceeding budget {budget}."
        )
    return nx, ny, npl, mesh


def _max_budgeted_mesh_for_ny(
    planner_geometry: Mapping[str, Any],
    settings: Mapping[str, Any],
    budget: int,
    ny: int,
):
    lo = 24
    hi = plume_mesh_planner.nx_for_lip_isotropy(ny, planner_geometry)
    best = None

    while lo <= hi:
        nx = (lo + hi) // 2
        candidate = _validated_plume_mesh_fast(planner_geometry, settings, nx, ny)
        if candidate is not None and candidate[2].n_cells <= budget:
            best = candidate
            lo = nx + 1
        else:
            hi = nx - 1

    if best is None:
        return None
    nx, npl, mesh = best
    return best


def _validated_plume_mesh_fast(planner_geometry: Mapping[str, Any], settings: Mapping[str, Any], nx: int, ny: int):
    growth_max = float(settings["planner"]["growth_max"])
    npl = _solve_npl_with_planner_constraints(nx, ny, planner_geometry, growth_max)
    if npl is None:
        return None
    mesh = plume_mesh_planner.build(nx, ny, npl, planner_geometry)
    if mesh.plume_growth is None or mesh.plume_growth > growth_max:
        return None
    return nx, npl, mesh


def _solve_npl_with_planner_constraints(
    nx: int,
    ny: int,
    planner_geometry: Mapping[str, Any],
    growth_max: float,
):
    dx0 = plume_mesh_planner.last_nozzle_dx(nx, planner_geometry)
    npl = int(
        math.ceil(
            math.log1p((growth_max - 1.0) * planner_geometry["Lp"] / dx0)
            / math.log(growth_max)
        )
    )
    npl = max(npl, 8)
    dx_max = planner_geometry.get("dx_plume_max")
    for candidate in range(npl, npl + 4000):
        try:
            mesh = plume_mesh_planner.build(nx, ny, candidate, planner_geometry)
        except Exception:
            continue
        if mesh.plume_growth is None or mesh.plume_growth > growth_max:
            continue
        if dx_max is not None and mesh.plume_dx_last > dx_max:
            continue
        return candidate
    return None


def _stage_from_level(name: str, nx: int, ny: int, nx_plume: int, controls: Mapping[str, Any]) -> Dict[str, Any]:
    return {
        "name": name,
        "nx": int(nx),
        "ny": int(ny),
        "nx_plume": int(nx_plume),
        "cfl": float(controls["cfl"]),
        "max_iter": int(controls["max_iter"]),
        "wall_limit": controls["wall_limit"],
        "tol": float(controls.get("tol", V2_STAGED_PLUME_COMMON["tol"])),
    }


def _build_stage_context(
    values: Mapping[str, Any],
    solver_profile: str,
    p0: float,
    T0: float,
    ambient_pressure: float,
    ambient_temperature: float,
    plume_enabled: bool,
    plume_length: float,
    farfield_height: float,
    gas,
    stage: Mapping[str, Any],
    settings: Mapping[str, Any],
):
    nx_plume = int(stage["nx_plume"]) if plume_enabled else 0
    mesh = v2.Mesh(
        nx_noz=int(stage["nx"]),
        ny=int(stage["ny"]),
        nx_plume=nx_plume,
        Lc=settings["L_conv"],
        Ld=values["diffuserLength"],
        Lp=plume_length if plume_enabled else 0.0,
        h_in=0.5 * settings["D_inlet"],
        h_t=0.5 * settings["D_throat"],
        h_e=0.5 * values["outletDiameter"],
        Hmax=farfield_height,
        profile=solver_profile,
        cluster=settings["cluster"],
        axisym=settings["axisym"],
        theta_n=22.0,
        theta_e=8.0,
        cluster_mode=settings["cluster_mode"],
        se_n=settings["se_n"],
        se_p=settings["se_p"],
        se_trunc=settings["se_trunc"],
    )
    iso = v2.Isentrope(gas, T0, p0)
    cfg = {
        "p0": p0,
        "T0": T0,
        "p_amb": ambient_pressure,
        "T_amb": ambient_temperature,
        "outlet": "pressure" if plume_enabled else "supersonic",
        "pb": ambient_pressure,
        "p_thrust_ref": ambient_pressure if plume_enabled else 0.0,
        "order": settings["order"],
        "cfl": float(stage["cfl"]),
        "tol": float(stage.get("tol", settings["tol"])),
        "max_iter": int(stage["max_iter"]),
        "irs_eps": settings["irs_eps"],
        "irs_passes": settings["irs_passes"],
        "log_every": settings["log_every"],
        "iso": iso,
        "inlet_axial": True,
        "shock_sp_min": settings["shock_sp_min"],
        "shock_mn_min": 1.02,
        "shock_probe": 3,
    }
    th = v2.theory_1d(mesh, gas, cfg, iso)
    return mesh, iso, cfg, th


def _load_stage_initial_state(
    checkpoint_path: Path,
    mesh,
    gas,
    cfg,
    th,
    stage_index: int,
    run_id: str,
    settings: Mapping[str, Any],
):
    if stage_index == 0:
        U = v2.initial_state(mesh, gas, cfg, th)
        if mesh.nx_plume > 0 and settings.get("plume_initial_state") == "ambient":
            U = _initialize_plume_to_ambient(U, mesh, gas, cfg)
            return U, 0, -1.0, [], False, "cold-ambient-plume"
        return U, 0, -1.0, [], False, "cold"
    if not checkpoint_path.exists():
        raise StageInitializationError(
            f"Stage {stage_index} requires request-local checkpoint '{checkpoint_path}', but it does not exist."
        )

    try:
        with np.load(checkpoint_path, allow_pickle=False) as archive:
            U_old = archive["U"]
            saved_it = int(archive["it"])
            saved_res0 = float(archive["res0"])
            saved_hist = [tuple(row) for row in np.asarray(archive["hist"])]
            saved_conv = bool(archive["conv"])
    except Exception as exc:
        raise StageInitializationError(
            f"Stage {stage_index} could not load request-local checkpoint '{checkpoint_path}': {exc}"
        ) from exc

    if U_old.ndim != 3 or U_old.shape[0] != 4:
        raise StageInitializationError(
            f"Stage {stage_index} checkpoint has invalid state shape {getattr(U_old, 'shape', None)}."
        )
    if not np.all(np.isfinite(U_old)):
        raise StageInitializationError(
            f"Stage {stage_index} checkpoint contains non-finite state values."
        )

    if U_old.shape[1:] == (mesh.ny, mesh.nx):
        return np.array(U_old, copy=True), saved_it, saved_res0, saved_hist, saved_conv, "same-shape-restart"

    U = v2.interpolate_state(U_old, U_old.shape[1:], mesh, gas)
    if not np.all(np.isfinite(U)):
        raise StageInitializationError(
            f"Stage {stage_index} CEE interpolate_state produced non-finite state values."
        )
    return U, 0, -1.0, [], False, "cee-interpolate-state"


def _initialize_plume_to_ambient(U, mesh, gas, cfg):
    W = gas.cons_to_prim(U)
    plume_columns = np.asarray(mesh.plume_cols, dtype=bool)
    if not np.any(plume_columns):
        return U

    T_amb = float(cfg["T_amb"])
    p_amb = float(cfg["p_amb"])
    R_amb = float(np.asarray(gas.R_eff(np.array(T_amb), np.array(1.0))).ravel()[0])
    rho_amb = p_amb / (R_amb * T_amb)
    W[0, :, plume_columns] = rho_amb
    W[1, :, plume_columns] = 0.0
    W[2, :, plume_columns] = 0.0
    W[3, :, plume_columns] = p_amb
    return gas.prim_to_cons(W)


def _validate_state_matches_mesh(U, mesh, stage_name: str) -> None:
    state_shape = getattr(U, "shape", None)
    expected_shape = (4, int(mesh.ny), int(mesh.nx))
    if state_shape != expected_shape:
        raise SolverSerializationError(
            "Selected solver state does not match selected mesh before serialization "
            f"| stage={stage_name} | U shape={state_shape} | expected={expected_shape}"
        )


def _finite_field_stats(values) -> Dict[str, Any]:
    array = np.asarray(values, dtype=float)
    total_count = int(array.size)
    finite = np.isfinite(array)
    finite_count = int(np.count_nonzero(finite))
    non_finite_count = total_count - finite_count
    if finite_count == 0:
        return {
            "min": None,
            "max": None,
            "mean": None,
            "finiteCount": finite_count,
            "totalCount": total_count,
            "nonFiniteCount": non_finite_count,
        }

    finite_values = array[finite]
    return {
        "min": float(np.min(finite_values)),
        "max": float(np.max(finite_values)),
        "mean": float(np.mean(finite_values)),
        "finiteCount": finite_count,
        "totalCount": total_count,
        "nonFiniteCount": non_finite_count,
    }


def _format_field_summary_line(label: str, units: str, stats: Mapping[str, Any]) -> str:
    if stats["finiteCount"] == 0:
        value_text = "min=n/a max=n/a mean=n/a"
    else:
        value_text = (
            f"min={stats['min']:.6g} "
            f"max={stats['max']:.6g} "
            f"mean={stats['mean']:.6g}"
        )
    return (
        f"{label} ({units}): {value_text} | "
        f"finite={stats['finiteCount']}/{stats['totalCount']} | "
        f"nonFinite={stats['nonFiniteCount']}"
    )


def _log_cee_stage_field_summary(
    run_id: str,
    stage_name: str,
    iterations: int,
    relative_residual: float,
    converged: bool,
    mesh,
    gas,
    cfg,
    U,
) -> None:
    try:
        _validate_state_matches_mesh(U, mesh, stage_name)
        W = gas.cons_to_prim(U)
        fields = v2.derived_fields(mesh, gas, cfg, W)
        summaries = [
            _format_field_summary_line("Mach", "dimensionless", _finite_field_stats(fields["M"])),
            _format_field_summary_line("Velocity", "m/s", _finite_field_stats(fields["V"])),
            _format_field_summary_line("Pressure", "Pa", _finite_field_stats(fields["p"])),
            _format_field_summary_line("Temperature", "K", _finite_field_stats(fields["T"])),
            _format_field_summary_line("Density", "kg/m^3", _finite_field_stats(fields["rho"])),
        ]
        logger.info(
            "\nCEE STAGE FIELD SUMMARY\n"
            "run=%s\n"
            "stage=%s\n"
            "iteration=%s\n"
            "relativeResidual=%s\n"
            "converged=%s\n"
            "mesh=nx=%s ny=%s npl=%s totalCells=%s\n"
            "%s\n"
            "END CEE STAGE FIELD SUMMARY",
            run_id,
            stage_name,
            int(iterations),
            float(relative_residual),
            bool(converged),
            int(mesh.nx_noz),
            int(mesh.ny),
            int(mesh.nx_plume),
            int(mesh.n_cells),
            "\n".join(summaries),
        )
    except Exception as exc:
        logger.exception(
            "[Backend][run=%s] Could not generate CEE stage field diagnostic summary "
            "| stage=%s | error=%s",
            run_id,
            stage_name,
            exc,
        )


def _save_stage_checkpoint(checkpoint_path: Path, U, iterations: int, res0: float, history, converged: bool) -> None:
    if not np.all(np.isfinite(U)):
        raise StageCheckpointError("Refusing to save non-finite V2 stage checkpoint.")

    tmp_path = checkpoint_path.with_name(checkpoint_path.stem + ".tmp.npz")
    np.savez_compressed(
        tmp_path,
        U=U,
        it=int(iterations),
        res0=float(res0),
        hist=np.asarray(history),
        conv=bool(converged),
    )
    os.replace(tmp_path, checkpoint_path)


def _build_failure_mesh(
    values: Mapping[str, Any],
    solver_profile: str,
    plume_enabled: bool,
    plume_length: float,
    farfield_height: float,
    final_stage: Mapping[str, Any],
    settings: Mapping[str, Any],
):
    nx_plume = int(final_stage["nx_plume"]) if plume_enabled else 0
    return v2.Mesh(
        nx_noz=int(final_stage["nx"] if plume_enabled else V2_NUMERICS["nx"]),
        ny=int(final_stage["ny"] if plume_enabled else V2_NUMERICS["ny"]),
        nx_plume=nx_plume,
        Lc=settings["L_conv"],
        Ld=values["diffuserLength"],
        Lp=plume_length if plume_enabled else 0.0,
        h_in=0.5 * settings["D_inlet"],
        h_t=0.5 * settings["D_throat"],
        h_e=0.5 * values["outletDiameter"],
        Hmax=farfield_height,
        profile=solver_profile,
        cluster=settings["cluster"],
        axisym=settings["axisym"],
        theta_n=22.0,
        theta_e=8.0,
        cluster_mode=settings["cluster_mode"],
        se_n=settings["se_n"],
        se_p=settings["se_p"],
        se_trunc=settings["se_trunc"],
    )


def _build_planning_failure_response(
    values: Mapping[str, Any],
    solver_profile: str,
    ambient_pressure: float,
    ambient_temperature: float,
    plume_enabled: bool,
    settings: Mapping[str, Any],
    message: str,
) -> Dict[str, Any]:
    return {
        "success": False,
        "error": f"V2 plume mesh planning failed: {message}",
        "metadata": {
            "solver": "v2",
            "profile": values["diffuserProfile"],
            "solverProfile": solver_profile,
            "failureType": "MeshPlanningFailure",
            "exitCode": None,
            "nx": None,
            "ny": None,
            "nxTotal": None,
            "nxNozzle": None,
            "nxPlume": None,
            "totalCells": 0,
            "nozzlePointCount": 0,
            "plumePointCount": 0,
            "plumeEnabled": bool(plume_enabled),
            "plumeFactor": float(settings["plume_factor"]),
            "plumeLength": None,
            "plumeXMin": None,
            "plumeXMax": None,
            "lipIndex": None,
            "ambientPressurePa": ambient_pressure,
            "ambientTemperatureK": ambient_temperature,
            "iterations": None,
            "converged": False,
            "relativeResidual": None,
            "pressureUnit": "Pa",
            "temperatureUnit": "K",
            "densityUnit": "kg/m3",
            "velocityUnit": "m/s",
            "inletPressureType": "stagnation",
            "inletTemperatureType": "stagnation",
            "inletBoundaryCondition": "V2 characteristic stagnation inlet from p0/T0",
        },
        "input": dict(values),
        "fixed": {
            "inletDiameter": settings["D_inlet"],
            "throatDiameter": settings["D_throat"],
            "convergingLength": settings["L_conv"],
            "meshCluster": settings["cluster"],
            "order": settings["order"],
            "cfl": None,
            "maxIterations": None,
            "tolerance": settings["tol"],
        },
        "summary": {},
        "points": [],
        "plumePoints": [],
    }


def _extract_values(request: Mapping[str, Any]) -> Dict[str, Any]:
    return {
        "outletDiameter": float(_get(request, "outletDiameter")),
        "diffuserLength": float(_get(request, "diffuserLength")),
        "diffuserProfile": str(_get(request, "diffuserProfile")),
        "inletTemperatureK": float(_get(request, "inletTemperatureK")),
        "inletPressureBar": float(_get(request, "inletPressureBar")),
    }


def _build_solver_failure_response(
    values: Mapping[str, Any],
    solver_profile: str,
    mesh,
    ambient_pressure: float,
    ambient_temperature: float,
    plume_enabled: bool,
    settings: Mapping[str, Any],
    message: str,
    error_type: str,
    exit_code: int = None,
) -> Dict[str, Any]:
    nozzle_columns = ~mesh.plume_cols if mesh.nx_plume > 0 else np.ones(mesh.nx, dtype=bool)
    plume_columns = mesh.plume_cols if mesh.nx_plume > 0 else np.zeros(mesh.nx, dtype=bool)
    return {
        "success": False,
        "error": message,
        "metadata": {
            "solver": "v2",
            "profile": values["diffuserProfile"],
            "solverProfile": solver_profile,
            "failureType": error_type,
            "exitCode": exit_code,
            "nx": int(np.count_nonzero(nozzle_columns)),
            "ny": int(mesh.ny),
            "nxTotal": int(mesh.nx),
            "nxNozzle": int(mesh.nx_noz),
            "nxPlume": int(mesh.nx_plume),
            "totalCells": int(mesh.n_cells),
            "nozzlePointCount": 0,
            "plumePointCount": 0,
            "plumeEnabled": bool(plume_enabled),
            "plumeFactor": float(settings["plume_factor"]),
            "plumeLength": float(mesh.Lp),
            "plumeXMin": _column_min(mesh.xc, plume_columns),
            "plumeXMax": _column_max(mesh.xc, plume_columns),
            "lipIndex": int(mesh.lip),
            "ambientPressurePa": ambient_pressure,
            "ambientTemperatureK": ambient_temperature,
            "iterations": None,
            "converged": False,
            "relativeResidual": None,
            "pressureUnit": "Pa",
            "temperatureUnit": "K",
            "densityUnit": "kg/m3",
            "velocityUnit": "m/s",
            "inletPressureType": "stagnation",
            "inletTemperatureType": "stagnation",
            "inletBoundaryCondition": "V2 characteristic stagnation inlet from p0/T0",
        },
        "input": dict(values),
        "fixed": {
            "inletDiameter": settings["D_inlet"],
            "throatDiameter": settings["D_throat"],
            "convergingLength": settings["L_conv"],
            "meshCluster": settings["cluster"],
            "order": settings["order"],
            "cfl": V2_NUMERICS["cfl"],
            "maxIterations": V2_NUMERICS["max_iter"],
            "tolerance": settings["tol"],
        },
        "summary": {},
        "points": [],
        "plumePoints": [],
    }


def _serialize_solver_response(
    values: Mapping[str, Any],
    solver_profile: str,
    mesh,
    gas,
    cfg,
    U,
    iterations: int,
    history,
    converged: bool,
    result_stage: Mapping[str, Any],
    result_stage_index: int,
    result_stage_pass: int,
    initialization: str,
    result_metadata: Mapping[str, Any],
    settings: Mapping[str, Any],
    ambient_pressure: float,
    ambient_temperature: float,
    plume_enabled: bool,
    runtime: float,
    run_id: str,
    progress_callback: ProgressCallback = None,
    stage_count: int = None,
) -> Dict[str, Any]:
    _validate_state_matches_mesh(U, mesh, result_stage["name"])
    W = gas.cons_to_prim(U)
    fields = v2.derived_fields(mesh, gas, cfg, W)
    _validate_fields(mesh, fields)

    nozzle_columns = ~mesh.plume_cols if mesh.nx_plume > 0 else np.ones(mesh.nx, dtype=bool)
    plume_columns = mesh.plume_cols if mesh.nx_plume > 0 else np.zeros(mesh.nx, dtype=bool)
    points = _build_unity_points(mesh, fields, nozzle_columns)
    plume_points = _build_unity_points(mesh, fields, plume_columns)
    cee_mesh = _build_cee_mesh_block(mesh, fields)
    summary = _build_summary(fields, nozzle_columns)
    metadata = dict(result_metadata or {})
    true_convergence_tolerance = float(settings.get("true_convergence_tolerance", settings["tol"]))
    final_residual = float(metadata.get("visualizationBestResidual", float(history[-1][1]) if history else 1.0))
    residual_extra_iterations = [iterations]
    if "passEndIteration" in metadata:
        residual_extra_iterations.append(metadata["passEndIteration"])
    residual_samples = metadata.get(
        "residualHistorySamples",
        _residual_history_samples(
            history,
            settings.get("residual_sample_interval", 250),
            residual_extra_iterations,
        ),
    )

    logger.info(
        "[Backend][run=%s] V2 solver result | initialization=%s | wallLimit=%s | converged=%s | iterations=%s | residual=%s | runtime=%.2f s | points=%s | plumePoints=%s",
        run_id,
        initialization,
        None,
        converged,
        iterations,
        final_residual,
        runtime,
        len(points),
        len(plume_points),
    )
    _report_progress(
        progress_callback,
        run_id,
        state="complete",
        message="Solver completed.",
        stage="complete",
        stageIndex=None,
        stagePass=None,
        mesh={"nx": int(mesh.nx_noz), "ny": int(mesh.ny), "npl": int(mesh.nx_plume)},
        cfl=float(cfg["cfl"]),
        initialization=initialization,
        iteration=int(iterations),
        residual=final_residual,
        targetResidual=float(cfg["tol"]),
        converged=bool(converged),
        finiteNonConvergedVisualization=bool(
            metadata.get(
                "finiteNonConvergedVisualization",
                not converged and settings.get("allow_finite_nonconverged_visualization", False),
            )
        ),
        visualizationResidualThreshold=metadata.get("visualizationResidualThreshold"),
        visualizationBestResidual=metadata.get("visualizationBestResidual"),
        visualizationBestIteration=metadata.get("visualizationBestIteration"),
        coarseTransferThreshold=metadata.get("coarseTransferThreshold"),
        coarseTransferIteration=metadata.get("coarseTransferIteration"),
        coarseTransferResidual=metadata.get("coarseTransferResidual"),
        stage1Converged=metadata.get("stage1Converged"),
        passEndIteration=metadata.get("passEndIteration"),
        passEndResidual=metadata.get("passEndResidual"),
        residualHistorySamples=residual_samples,
        stageCount=stage_count,
    )

    return {
        "success": True,
        "metadata": {
            "solver": "v2",
            "profile": values["diffuserProfile"],
            "solverProfile": solver_profile,
            "nx": int(np.count_nonzero(nozzle_columns)),
            "ny": int(mesh.ny),
            "nxTotal": int(mesh.nx),
            "nxNozzle": int(mesh.nx_noz),
            "nxPlume": int(mesh.nx_plume),
            "totalCells": int(mesh.n_cells),
            "nozzlePointCount": int(len(points)),
            "plumePointCount": int(len(plume_points)),
            "plumeEnabled": bool(plume_enabled),
            "plumeFactor": float(settings["plume_factor"]),
            "plumeLength": float(mesh.Lp),
            "plumeXMin": _column_min(mesh.xc, plume_columns),
            "plumeXMax": _column_max(mesh.xc, plume_columns),
            "lipIndex": int(mesh.lip),
            "ambientPressurePa": ambient_pressure,
            "ambientTemperatureK": ambient_temperature,
            "iterations": int(iterations),
            "converged": bool(converged),
            "relativeResidual": final_residual,
            "visualizationStage": metadata.get("visualizationStage", result_stage["name"]),
            "visualizationStageIndex": int(metadata.get("visualizationStageIndex", result_stage_index)),
            "visualizationStagePass": int(metadata.get("visualizationStagePass", result_stage_pass)),
            "finiteNonConvergedVisualization": bool(
                metadata.get(
                    "finiteNonConvergedVisualization",
                    not converged and settings.get("allow_finite_nonconverged_visualization", False),
                )
            ),
            "trueConvergenceTolerance": true_convergence_tolerance,
            "visualizationResidualThreshold": metadata.get("visualizationResidualThreshold"),
            "visualizationBestResidual": metadata.get("visualizationBestResidual"),
            "visualizationBestIteration": metadata.get("visualizationBestIteration"),
            "visualizationNx": metadata.get("visualizationNx"),
            "visualizationNy": metadata.get("visualizationNy"),
            "visualizationNpl": metadata.get("visualizationNpl"),
            "stageResidualHistorySamples": metadata.get("stageResidualHistorySamples"),
            "coarseTransferThreshold": metadata.get("coarseTransferThreshold"),
            "coarseTransferIteration": metadata.get("coarseTransferIteration"),
            "coarseTransferResidual": metadata.get("coarseTransferResidual"),
            "stage1Converged": metadata.get("stage1Converged"),
            "passEndIteration": metadata.get("passEndIteration"),
            "passEndResidual": metadata.get("passEndResidual"),
            "residualSampleInterval": int(settings.get("residual_sample_interval", 250)),
            "residualHistorySamples": residual_samples,
            "pressureUnit": "Pa",
            "temperatureUnit": "K",
            "densityUnit": "kg/m3",
            "velocityUnit": "m/s",
            "inletPressureType": "stagnation",
            "inletTemperatureType": "stagnation",
            "inletBoundaryCondition": "V2 characteristic stagnation inlet from p0/T0",
        },
        "input": values,
        "fixed": {
            "inletDiameter": settings["D_inlet"],
            "throatDiameter": settings["D_throat"],
            "convergingLength": settings["L_conv"],
            "meshCluster": settings["cluster"],
            "order": cfg["order"],
            "cfl": cfg["cfl"],
            "maxIterations": cfg["max_iter"],
            "tolerance": cfg["tol"],
        },
        "summary": summary,
        "ceeMesh": cee_mesh,
        "points": points,
        "plumePoints": plume_points,
    }


def _get(request: Mapping[str, Any], key: str) -> Any:
    if hasattr(request, key):
        return getattr(request, key)
    return request[key]


def _validate_values(values: Mapping[str, Any]) -> None:
    profile = values["diffuserProfile"]
    if profile not in UNITY_PROFILE_TO_V2:
        raise ValueError(
            "Invalid diffuserProfile. Expected one of: "
            + ", ".join(UNITY_PROFILE_TO_V2.keys())
            + "."
        )

    for key, (minimum, maximum) in UNITY_RANGES.items():
        value = values[key]
        if not np.isfinite(value) or value < minimum or value > maximum:
            raise ValueError(f"{key}={value} is outside range {minimum} to {maximum}.")

    if values["outletDiameter"] <= v2.DEFAULT_GEOM["D_throat"]:
        raise ValueError("outletDiameter must be larger than the CEE default throat diameter.")


def _validate_fields(mesh, fields: Mapping[str, Any]) -> None:
    required = ("M", "p", "T", "rho", "u", "v", "V")
    for key in required:
        if key not in fields:
            raise RuntimeError(f"V2 solver did not return field '{key}'.")

        values = fields[key]
        if values.shape != (mesh.ny, mesh.nx):
            raise RuntimeError(
                f"V2 field '{key}' shape {values.shape} does not match grid {(mesh.ny, mesh.nx)}."
            )

        if not np.all(np.isfinite(values)):
            raise RuntimeError(f"V2 field '{key}' contains non-finite values.")


def _build_unity_points(mesh, fields: Mapping[str, Any], column_mask):
    points = []
    axial_indices = np.where(column_mask)[0]
    for j in range(mesh.ny):
        for i in axial_indices:
            points.append(
                {
                    "x": float(mesh.xc[j, i]),
                    "y": float(mesh.yc[j, i]),
                    "mach": float(fields["M"][j, i]),
                    "temperature": float(fields["T"][j, i]),
                    "pressure": float(fields["p"][j, i]),
                    "density": float(fields["rho"][j, i]),
                    "velocityX": float(fields["u"][j, i]),
                    "velocityY": float(fields["v"][j, i]),
                    "speed": float(fields["V"][j, i]),
                    "velocity": float(fields["V"][j, i]),
                }
            )
    return points


def _build_cee_mesh_block(mesh, fields: Mapping[str, Any]) -> Dict[str, Any]:
    node_x = np.asarray(mesh.Xn, dtype=float)
    node_y = np.asarray(mesh.Yn, dtype=float)
    if node_x.shape != (mesh.ny + 1, mesh.nx + 1) or node_y.shape != (mesh.ny + 1, mesh.nx + 1):
        raise SolverSerializationError(
            "CEE node coordinate shape does not match mesh dimensions: "
            f"Xn={node_x.shape}, Yn={node_y.shape}, expected={(mesh.ny + 1, mesh.nx + 1)}."
        )

    field_arrays = {
        "mach": np.asarray(fields["M"], dtype=float),
        "pressure": np.asarray(fields["p"], dtype=float),
        "temperature": np.asarray(fields["T"], dtype=float),
        "velocityX": np.asarray(fields["u"], dtype=float),
        "velocityY": np.asarray(fields["v"], dtype=float),
        "velocity": np.asarray(fields["V"], dtype=float),
        "density": np.asarray(fields["rho"], dtype=float),
    }
    for field_name, field_values in field_arrays.items():
        if field_values.shape != (mesh.ny, mesh.nx):
            raise SolverSerializationError(
                f"CEE {field_name} field shape {field_values.shape} does not match mesh dimensions {(mesh.ny, mesh.nx)}."
            )

    cells = []
    for j in range(mesh.ny):
        for i in range(mesh.nx):
            cell_id = int(j * mesh.nx + i)
            if hasattr(mesh, "cell_id") and int(mesh.cell_id[j, i]) != cell_id:
                raise SolverSerializationError(
                    f"CEE cell id mismatch at i={i}, j={j}: mesh.cell_id={int(mesh.cell_id[j, i])}, expected={cell_id}."
                )

            cells.append(
                {
                    "cellId": cell_id,
                    "i": int(i),
                    "j": int(j),
                    "zone": str(mesh.zone[j, i]),
                    "region": "plume" if bool(mesh.plume_cols[i]) else "nozzle",
                    "mach": float(field_arrays["mach"][j, i]),
                    "pressure": float(field_arrays["pressure"][j, i]),
                    "temperature": float(field_arrays["temperature"][j, i]),
                    "velocityX": float(field_arrays["velocityX"][j, i]),
                    "velocityY": float(field_arrays["velocityY"][j, i]),
                    "velocity": float(field_arrays["velocity"][j, i]),
                    "density": float(field_arrays["density"][j, i]),
                }
            )

    return {
        "nx": int(mesh.nx),
        "ny": int(mesh.ny),
        "nxNozzle": int(mesh.nx_noz),
        "nxPlume": int(mesh.nx_plume),
        "axisymmetric": bool(mesh.axisym),
        "hasFullScalars": True,
        "nodeX": [float(value) for value in node_x.ravel(order="C")],
        "nodeY": [float(value) for value in node_y.ravel(order="C")],
        "cells": cells,
    }


def _build_summary(fields: Mapping[str, Any], column_mask) -> Dict[str, float]:
    selected = np.asarray(column_mask, dtype=bool)
    return {
        "minMach": float(np.nanmin(fields["M"][:, selected])),
        "maxMach": float(np.nanmax(fields["M"][:, selected])),
        "minTemperature": float(np.nanmin(fields["T"][:, selected])),
        "maxTemperature": float(np.nanmax(fields["T"][:, selected])),
        "minPressure": float(np.nanmin(fields["p"][:, selected])),
        "maxPressure": float(np.nanmax(fields["p"][:, selected])),
        "minDensity": float(np.nanmin(fields["rho"][:, selected])),
        "maxDensity": float(np.nanmax(fields["rho"][:, selected])),
        "minVelocity": float(np.nanmin(fields["V"][:, selected])),
        "maxVelocity": float(np.nanmax(fields["V"][:, selected])),
    }


def _column_min(values, column_mask):
    if not np.any(column_mask):
        return None
    return float(np.nanmin(values[:, column_mask]))


def _column_max(values, column_mask):
    if not np.any(column_mask):
        return None
    return float(np.nanmax(values[:, column_mask]))
