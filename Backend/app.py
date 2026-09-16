import json
import logging
import multiprocessing
import os
import re
import sys
import time
import traceback
import uuid
from pathlib import Path
from typing import Any, Dict, Literal, Optional

import numpy as np
from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict, Field

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
logger = logging.getLogger("nozzleviz.backend")

try:
    from nozzleviz_solver_config import V2_RUNTIME_RUN_DIR_NAME
    from solver_adapter import continue_unity_case_to_convergence, get_configured_solver_mode, solve_unity_case
except Exception:
    logger.exception("[Backend] solver adapter import failed")
    solve_unity_case = None
    continue_unity_case_to_convergence = None
    get_configured_solver_mode = None
    V2_RUNTIME_RUN_DIR_NAME = "runtime_runs"


BACKEND_DIR = Path(__file__).resolve().parent
RUNTIME_RUN_ROOT = BACKEND_DIR / V2_RUNTIME_RUN_DIR_NAME
STATUS_FILE_NAME = "job_status.json"
RESULT_FILE_NAME = "result.json"
PROGRESS_WRITE_INTERVAL_SECONDS = 2.0
CEE_PROGRESS_LINE_RE = re.compile(
    r"\biter\s+(?P<iteration>\d+)\b.*?\bres=(?P<res>[+\-0-9.eE]+)\b.*?\brel=(?P<rel>[+\-0-9.eE]+)\b"
)


class SolverRequestModel(BaseModel):
    model_config = ConfigDict(extra="forbid")

    outletDiameter: float = Field(..., ge=2.2, le=20.0)
    diffuserLength: float = Field(..., ge=2.0, le=100.0)
    diffuserProfile: Literal["Ellipse", "Superelliptical", "Cosine", "Conical"] = Field(...)
    # V2 uses a characteristic stagnation inlet from p0/T0; inlet Mach is not a Unity input.
    inletTemperatureK: float = Field(..., ge=2200.0, le=2500.0)
    inletPressureBar: float = Field(..., ge=10.0, le=30.0)


app = FastAPI(title="NozzleViz CFD Solver API")

app.add_middleware(
    CORSMiddleware,
    allow_origins=[
        "http://localhost",
        "http://127.0.0.1",
    ],
    allow_origin_regex=r"^http://(localhost|127\.0\.0\.1)(:\d+)?$",
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

_jobs: Dict[str, Dict[str, Any]] = {}


def _solver_available() -> bool:
    return callable(solve_unity_case)


@app.get("/health")
def health() -> Dict[str, Any]:
    solver_mode = "unavailable"
    if callable(get_configured_solver_mode):
        try:
            solver_mode = get_configured_solver_mode()
        except ValueError:
            solver_mode = "invalid"

    return {
        "status": "ok",
        "solverAvailable": _solver_available(),
        "solverMode": solver_mode,
    }


@app.post("/solve")
def solve(request: SolverRequestModel) -> Dict[str, Any]:
    logger.info("[Backend] /solve job request received")
    if not _solver_available():
        raise HTTPException(status_code=500, detail="CFD solver is not available.")

    active = _get_active_job()
    if active is not None:
        job_id = active["jobId"]
        status = _read_job_status(_job_dir(job_id)) or _status_from_record(active)
        logger.warning("[Backend][run=%s] Rejecting /solve because job is already active", job_id)
        return JSONResponse(
            status_code=409,
            content={
                "success": False,
                "jobId": job_id,
                "status": status.get("state", "running"),
                "message": "A CFD solver job is already running.",
                "activeJob": status,
            },
        )

    job_id = uuid.uuid4().hex[:12]
    request_data = request.model_dump()
    run_dir = _job_dir(job_id)
    run_dir.mkdir(parents=True, exist_ok=True)
    start_time = time.time()

    _write_job_status(
        run_dir,
        {
            "success": True,
            "jobId": job_id,
            "state": "queued",
            "stage": None,
            "stageIndex": None,
            "stagePass": None,
            "mesh": None,
            "iteration": None,
            "residual": None,
            "converged": None,
            "runtimeSeconds": 0.0,
            "message": "Solver job queued.",
            "createdAt": start_time,
            "updatedAt": start_time,
            "request": request_data,
        },
    )

    process = multiprocessing.Process(
        target=_solve_job_worker,
        args=(job_id, request_data, str(run_dir)),
        daemon=False,
    )
    process.start()
    _jobs[job_id] = {
        "jobId": job_id,
        "process": process,
        "startedAt": start_time,
        "runDir": str(run_dir),
    }
    logger.info("[Backend][run=%s] Solver job process started | pid=%s", job_id, process.pid)

    return {
        "success": True,
        "jobId": job_id,
        "status": "running",
        "state": "running",
        "message": "CFD solver job started.",
    }


@app.get("/solve/{job_id}/status")
def solve_status(job_id: str) -> Dict[str, Any]:
    record = _jobs.get(job_id)
    run_dir = _job_dir(job_id)
    status = _read_job_status(run_dir)

    if status is None:
        if record is None:
            raise HTTPException(status_code=404, detail="Solver job not found.")
        status = _status_from_record(record)

    _refresh_process_state(job_id, status)
    status = _augment_status_from_checkpoint(run_dir, status)
    return status


@app.get("/solve/{job_id}/result")
def solve_result(job_id: str):
    run_dir = _job_dir(job_id)
    status = _read_job_status(run_dir)
    if status is None:
        raise HTTPException(status_code=404, detail="Solver job not found.")

    _refresh_process_state(job_id, status)
    state = status.get("state")
    result_path = run_dir / RESULT_FILE_NAME

    if state in ("queued", "running"):
        return JSONResponse(status_code=202, content=_augment_status_from_checkpoint(run_dir, status))

    if state == "cancelled":
        _write_cancelled_result(run_dir, job_id, status)
        with result_path.open("r", encoding="utf-8") as handle:
            return json.load(handle)

    if not result_path.exists():
        raise HTTPException(status_code=500, detail="Solver job finished without a result file.")

    with result_path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


@app.post("/solve/{job_id}/cancel")
def solve_cancel(job_id: str) -> Dict[str, Any]:
    run_dir = _job_dir(job_id)
    status = _read_job_status(run_dir)
    record = _jobs.get(job_id)
    if status is None and record is None:
        raise HTTPException(status_code=404, detail="Solver job not found.")
    if status is None:
        status = _status_from_record(record)

    _refresh_process_state(job_id, status)
    status = _read_job_status(run_dir) or status
    state = status.get("state")
    result_path = run_dir / RESULT_FILE_NAME
    if state != "complete" and result_path.exists():
        try:
            with result_path.open("r", encoding="utf-8") as handle:
                existing_result = json.load(handle)
            if isinstance(existing_result, dict) and existing_result.get("success", False):
                status.update(
                    {
                        "success": True,
                        "jobId": job_id,
                        "state": "complete",
                        "message": "Solver completed.",
                        "updatedAt": time.time(),
                    }
                )
                _write_job_status(run_dir, status)
                return status
        except Exception:
            logger.exception("[Backend][run=%s] Could not inspect existing result during cancel", job_id)
    if state == "complete":
        logger.info("[Backend][run=%s] Cancel ignored because job is already complete", job_id)
        return status
    if state == "cancelled":
        return status

    process = None if record is None else record.get("process")
    now = time.time()
    status.update(
        {
            "success": False,
            "jobId": job_id,
            "state": "cancelled",
            "message": "Solver job cancelled by user.",
            "cancelledAt": now,
            "updatedAt": now,
        }
    )
    _write_cancelled_result(run_dir, job_id, status)
    _write_job_status(run_dir, status)

    if process is not None and process.is_alive():
        logger.info("[Backend][run=%s] Terminating solver worker pid=%s", job_id, process.pid)
        process.terminate()
        process.join(timeout=5)
        if process.is_alive():
            logger.warning("[Backend][run=%s] Killing solver worker pid=%s after terminate timeout", job_id, process.pid)
            process.kill()
            process.join(timeout=2)

    return status


@app.post("/solve/{job_id}/continue")
def solve_continue(job_id: str) -> Dict[str, Any]:
    if not _solver_available() or not callable(continue_unity_case_to_convergence):
        raise HTTPException(status_code=500, detail="CFD solver continuation is not available.")

    active = _get_active_job()
    if active is not None:
        active_job_id = active["jobId"]
        status = _read_job_status(_job_dir(active_job_id)) or _status_from_record(active)
        return JSONResponse(
            status_code=409,
            content={
                "success": False,
                "jobId": active_job_id,
                "status": status.get("state", "running"),
                "message": "A CFD solver job is already running.",
                "activeJob": status,
            },
        )

    run_dir = _job_dir(job_id)
    status = _read_job_status(run_dir)
    result_path = run_dir / RESULT_FILE_NAME
    checkpoint_path = run_dir / "case.npz"
    if status is None or not result_path.exists() or not checkpoint_path.exists():
        raise HTTPException(status_code=404, detail="Completed solver job with checkpoint was not found.")

    request_data = status.get("request")
    if not isinstance(request_data, dict):
        try:
            with result_path.open("r", encoding="utf-8") as handle:
                result = json.load(handle)
            request_data = result.get("input")
        except Exception as exc:
            raise HTTPException(status_code=500, detail=f"Could not load original solver request: {exc}") from exc
    if not isinstance(request_data, dict):
        raise HTTPException(status_code=500, detail="Original solver request is unavailable.")

    now = time.time()
    status.update(
        {
            "success": True,
            "jobId": job_id,
            "state": "queued",
            "message": "Continue-to-convergence job queued.",
            "updatedAt": now,
            "continueToConvergence": True,
        }
    )
    _write_job_status(run_dir, status)

    process = multiprocessing.Process(
        target=_continue_job_worker,
        args=(job_id, request_data, str(run_dir)),
        daemon=False,
    )
    process.start()
    _jobs[job_id] = {
        "jobId": job_id,
        "process": process,
        "startedAt": now,
        "runDir": str(run_dir),
    }
    logger.info("[Backend][run=%s] Continue-to-convergence process started | pid=%s", job_id, process.pid)
    return {
        "success": True,
        "jobId": job_id,
        "status": "running",
        "state": "running",
        "message": "Continue-to-convergence job started.",
    }


def _solve_job_worker(job_id: str, request_data: Dict[str, Any], run_dir_text: str) -> None:
    run_dir = Path(run_dir_text)
    start_time = time.time()
    last_progress_write = 0.0

    def report_progress(payload: Dict[str, Any]) -> None:
        nonlocal last_progress_write
        current = _read_job_status(run_dir) or {}
        if current.get("state") == "cancelled":
            return
        now = time.time()
        if payload.get("_throttle", False) and now - last_progress_write < PROGRESS_WRITE_INTERVAL_SECONDS:
            return
        payload.pop("_throttle", None)
        current.update(payload)
        current["success"] = True
        current["jobId"] = job_id
        requested_state = payload.get("state", current.get("state", "running"))
        current["state"] = "running" if requested_state in ("complete", "failed") else requested_state
        current["runtimeSeconds"] = now - start_time
        current["updatedAt"] = now
        _write_job_status(run_dir, current)
        last_progress_write = now

    try:
        report_progress({"state": "running", "message": "Solver process started."})
        stdout_tee = _CeeProgressStdout(sys.stdout, report_progress)
        old_stdout = sys.stdout
        try:
            sys.stdout = stdout_tee
            result = solve_unity_case(request_data, run_id=job_id, progress_callback=report_progress)
        finally:
            sys.stdout = old_stdout
            stdout_tee.flush()
        if _is_job_cancelled(run_dir):
            logger.info("[Backend][run=%s] Worker result discarded because job was cancelled", job_id)
            return
        state = "complete" if isinstance(result, dict) and result.get("success", False) else "failed"
        message = "Solver completed." if state == "complete" else result.get("error", "Solver failed.")
        _write_json_atomic(run_dir / RESULT_FILE_NAME, result)
        if _is_job_cancelled(run_dir):
            logger.info("[Backend][run=%s] Final status skipped because job was cancelled", job_id)
            return
        final_status = _read_job_status(run_dir) or {}
        final_status.update(
            {
                "success": state == "complete",
                "jobId": job_id,
                "state": state,
                "message": message,
                "iteration": _metadata_value(result, "iterations"),
                "residual": _metadata_value(result, "relativeResidual"),
                "converged": _metadata_value(result, "converged"),
                "runtimeSeconds": time.time() - start_time,
                "updatedAt": time.time(),
            }
        )
        _write_job_status(run_dir, final_status)
    except BaseException as exc:
        logger.exception("[Backend][run=%s] Solver worker failed", job_id)
        if _is_job_cancelled(run_dir):
            return
        failure = {
            "success": False,
            "error": "Unexpected CFD solver worker failure.",
            "metadata": {
                "solver": "v2",
                "failureType": type(exc).__name__,
                "exceptionMessage": str(exc),
                "converged": False,
                "relativeResidual": None,
            },
            "input": request_data,
            "fixed": {},
            "summary": {},
            "points": [],
            "plumePoints": [],
        }
        _write_json_atomic(run_dir / RESULT_FILE_NAME, failure)
        if _is_job_cancelled(run_dir):
            return
        _write_job_status(
            run_dir,
            {
                "success": False,
                "jobId": job_id,
                "state": "failed",
                "stage": None,
                "stageIndex": None,
                "stagePass": None,
                "mesh": None,
                "iteration": None,
                "residual": None,
                "converged": False,
                "runtimeSeconds": time.time() - start_time,
                "message": f"Solver worker failed: {type(exc).__name__}: {exc}",
                "createdAt": start_time,
                "updatedAt": time.time(),
                "request": request_data,
            "traceback": traceback.format_exc(),
            },
        )


def _continue_job_worker(job_id: str, request_data: Dict[str, Any], run_dir_text: str) -> None:
    _run_worker(job_id, request_data, run_dir_text, continue_to_convergence=True)


def _run_worker(
    job_id: str,
    request_data: Dict[str, Any],
    run_dir_text: str,
    continue_to_convergence: bool = False,
) -> None:
    run_dir = Path(run_dir_text)
    start_time = time.time()
    last_progress_write = 0.0

    def report_progress(payload: Dict[str, Any]) -> None:
        nonlocal last_progress_write
        current = _read_job_status(run_dir) or {}
        if current.get("state") == "cancelled":
            return
        now = time.time()
        if payload.get("_throttle", False) and now - last_progress_write < PROGRESS_WRITE_INTERVAL_SECONDS:
            return
        payload.pop("_throttle", None)
        current.update(payload)
        current["success"] = True
        current["jobId"] = job_id
        requested_state = payload.get("state", current.get("state", "running"))
        current["state"] = "running" if requested_state in ("complete", "failed") else requested_state
        current["runtimeSeconds"] = now - start_time
        current["updatedAt"] = now
        current["continueToConvergence"] = continue_to_convergence
        _write_job_status(run_dir, current)
        last_progress_write = now

    try:
        report_progress(
            {
                "state": "running",
                "message": (
                    "Continue-to-convergence process started."
                    if continue_to_convergence
                    else "Solver process started."
                ),
            }
        )
        stdout_tee = _CeeProgressStdout(sys.stdout, report_progress)
        old_stdout = sys.stdout
        try:
            sys.stdout = stdout_tee
            if continue_to_convergence:
                result = continue_unity_case_to_convergence(
                    request_data,
                    run_id=job_id,
                    progress_callback=report_progress,
                )
            else:
                result = solve_unity_case(request_data, run_id=job_id, progress_callback=report_progress)
        finally:
            sys.stdout = old_stdout
            stdout_tee.flush()
        if _is_job_cancelled(run_dir):
            logger.info("[Backend][run=%s] Worker result discarded because job was cancelled", job_id)
            return
        state = "complete" if isinstance(result, dict) and result.get("success", False) else "failed"
        message = "Solver completed." if state == "complete" else result.get("error", "Solver failed.")
        _write_json_atomic(run_dir / RESULT_FILE_NAME, result)
        if _is_job_cancelled(run_dir):
            logger.info("[Backend][run=%s] Final status skipped because job was cancelled", job_id)
            return
        final_status = _read_job_status(run_dir) or {}
        final_status.update(
            {
                "success": state == "complete",
                "jobId": job_id,
                "state": state,
                "message": message,
                "iteration": _metadata_value(result, "iterations"),
                "residual": _metadata_value(result, "relativeResidual"),
                "converged": _metadata_value(result, "converged"),
                "runtimeSeconds": time.time() - start_time,
                "updatedAt": time.time(),
                "continueToConvergence": continue_to_convergence,
            }
        )
        _write_job_status(run_dir, final_status)
    except BaseException as exc:
        logger.exception("[Backend][run=%s] Solver worker failed", job_id)
        if _is_job_cancelled(run_dir):
            return
        failure = {
            "success": False,
            "error": "Unexpected CFD solver worker failure.",
            "metadata": {
                "solver": "v2",
                "failureType": type(exc).__name__,
                "exceptionMessage": str(exc),
                "converged": False,
                "relativeResidual": None,
            },
            "input": request_data,
            "fixed": {},
            "summary": {},
            "points": [],
            "plumePoints": [],
        }
        _write_json_atomic(run_dir / RESULT_FILE_NAME, failure)
        if _is_job_cancelled(run_dir):
            return
        _write_job_status(
            run_dir,
            {
                "success": False,
                "jobId": job_id,
                "state": "failed",
                "stage": None,
                "stageIndex": None,
                "stagePass": None,
                "mesh": None,
                "iteration": None,
                "residual": None,
                "converged": False,
                "runtimeSeconds": time.time() - start_time,
                "message": f"Solver worker failed: {type(exc).__name__}: {exc}",
                "createdAt": start_time,
                "updatedAt": time.time(),
                "request": request_data,
                "traceback": traceback.format_exc(),
                "continueToConvergence": continue_to_convergence,
            },
        )


class _CeeProgressStdout:
    def __init__(self, wrapped, progress_callback):
        self._wrapped = wrapped
        self._progress_callback = progress_callback
        self._buffer = ""

    def write(self, text: str) -> int:
        if text:
            self._wrapped.write(text)
            self._buffer += text
            while "\n" in self._buffer:
                line, self._buffer = self._buffer.split("\n", 1)
                self._handle_line(line)
        return len(text)

    def flush(self) -> None:
        if self._buffer:
            self._handle_line(self._buffer)
            self._buffer = ""
        self._wrapped.flush()

    def isatty(self) -> bool:
        return bool(getattr(self._wrapped, "isatty", lambda: False)())

    def _handle_line(self, line: str) -> None:
        match = CEE_PROGRESS_LINE_RE.search(line)
        if match is None:
            return
        try:
            iteration = int(match.group("iteration"))
            residual = float(match.group("rel"))
            raw_residual = float(match.group("res"))
        except ValueError:
            return
        self._progress_callback(
            {
                "state": "running",
                "iteration": iteration,
                "residual": residual,
                "rawResidual": raw_residual,
                "message": f"Running CEE march: iter {iteration} rel={residual:.3e}",
                "_throttle": True,
            }
        )


def _get_active_job() -> Optional[Dict[str, Any]]:
    for job_id, record in list(_jobs.items()):
        process = record.get("process")
        if process is not None and process.is_alive():
            return record
        _refresh_process_state(job_id, None)
    return None


def _refresh_process_state(job_id: str, status: Optional[Dict[str, Any]]) -> None:
    record = _jobs.get(job_id)
    if record is None:
        return

    process = record.get("process")
    if process is None or process.is_alive():
        return

    process.join(timeout=0)
    if status is None:
        status = _read_job_status(_job_dir(job_id))
    state = None if status is None else status.get("state")
    if state in ("queued", "running"):
        run_dir = _job_dir(job_id)
        failed_status = status or _status_from_record(record)
        failed_status.update(
            {
                "success": False,
                "state": "failed",
                "message": f"Solver process exited unexpectedly with code {process.exitcode}.",
                "updatedAt": time.time(),
                "runtimeSeconds": time.time() - float(record.get("startedAt", time.time())),
            }
        )
        _write_job_status(run_dir, failed_status)


def _is_job_cancelled(run_dir: Path) -> bool:
    status = _read_job_status(run_dir)
    return bool(status is not None and status.get("state") == "cancelled")


def _write_cancelled_result(run_dir: Path, job_id: str, status: Dict[str, Any]) -> None:
    result = {
        "success": False,
        "error": "CFD solver job was cancelled.",
        "metadata": {
            "solver": "v2",
            "failureType": "Cancelled",
            "jobId": job_id,
            "iterations": status.get("iteration"),
            "relativeResidual": status.get("residual"),
            "converged": False,
        },
        "input": status.get("request", {}),
        "fixed": {},
        "summary": {},
        "points": [],
        "plumePoints": [],
    }
    _write_json_atomic(run_dir / RESULT_FILE_NAME, result)


def _status_from_record(record: Dict[str, Any]) -> Dict[str, Any]:
    started_at = float(record.get("startedAt", time.time()))
    return {
        "success": True,
        "jobId": record["jobId"],
        "state": "running",
        "stage": None,
        "stageIndex": None,
        "stagePass": None,
        "mesh": None,
        "iteration": None,
        "residual": None,
        "converged": None,
        "runtimeSeconds": time.time() - started_at,
        "message": "Solver job running.",
        "createdAt": started_at,
        "updatedAt": time.time(),
    }


def _augment_status_from_checkpoint(run_dir: Path, status: Dict[str, Any]) -> Dict[str, Any]:
    checkpoint_path = run_dir / "case.npz"
    if not checkpoint_path.exists():
        return status

    try:
        with np.load(checkpoint_path, allow_pickle=False) as archive:
            history = archive["hist"]
            status["iteration"] = int(archive["it"])
            status["converged"] = bool(archive["conv"])
            status["residual"] = float(history[-1][1]) if len(history) else status.get("residual")
            U = archive["U"]
            if status.get("mesh") is None:
                status["mesh"] = {
                    "ny": int(U.shape[1]),
                    "nxTotal": int(U.shape[2]),
                }
            status["checkpointModifiedAt"] = checkpoint_path.stat().st_mtime
    except Exception:
        logger.exception("[Backend] Could not read checkpoint status from %s", checkpoint_path)
    return status


def _metadata_value(result: Any, key: str) -> Any:
    if not isinstance(result, dict):
        return None
    metadata = result.get("metadata")
    if not isinstance(metadata, dict):
        return None
    return metadata.get(key)


def _job_dir(job_id: str) -> Path:
    safe_job_id = "".join(ch for ch in str(job_id) if ch.isalnum() or ch in ("-", "_"))
    if not safe_job_id:
        raise HTTPException(status_code=400, detail="Invalid solver job ID.")
    return RUNTIME_RUN_ROOT / safe_job_id


def _read_job_status(run_dir: Path) -> Optional[Dict[str, Any]]:
    path = run_dir / STATUS_FILE_NAME
    if not path.exists():
        return None
    try:
        with path.open("r", encoding="utf-8") as handle:
            return json.load(handle)
    except json.JSONDecodeError:
        logger.warning("[Backend] Job status JSON is not readable yet: %s", path)
        return None


def _write_job_status(run_dir: Path, payload: Dict[str, Any]) -> None:
    run_dir.mkdir(parents=True, exist_ok=True)
    _write_json_atomic(run_dir / STATUS_FILE_NAME, payload)


def _write_json_atomic(path: Path, payload: Any) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = path.with_name(path.name + f".{os.getpid()}.tmp")
    with tmp_path.open("w", encoding="utf-8") as handle:
        json.dump(payload, handle, ensure_ascii=True, allow_nan=False)
    os.replace(tmp_path, path)
