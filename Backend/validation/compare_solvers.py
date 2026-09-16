import contextlib
import csv
import io
import json
import math
import sys
import time
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
BACKEND = ROOT / "Backend"
if str(BACKEND) not in sys.path:
    sys.path.insert(0, str(BACKEND))

import cd_nozzle_solver as current_solver
import solver_adapter


OUT_DIR = Path(__file__).resolve().parent
COMMON_X = np.linspace(0.0, 1.0, 101)

CASES = [
    {
        "name": "A_mild",
        "outletDiameter": 5.0,
        "diffuserLength": 45.0,
        "diffuserProfile": "Cosine",
        "inletMach": 0.08,
        "inletTemperatureK": 2250.0,
        "inletPressureBar": 12.0,
    },
    {
        "name": "B_representative",
        "outletDiameter": 8.9,
        "diffuserLength": 35.0,
        "diffuserProfile": "Cosine",
        "inletMach": 0.16,
        "inletTemperatureK": 2350.0,
        "inletPressureBar": 20.0,
    },
    {
        "name": "C_strong_expansion",
        "outletDiameter": 16.0,
        "diffuserLength": 70.0,
        "diffuserProfile": "Conical",
        "inletMach": 0.25,
        "inletTemperatureK": 450.0,
        "inletPressureBar": 5.0,
    },
    {
        "name": "D_superelliptical",
        "outletDiameter": 10.0,
        "diffuserLength": 50.0,
        "diffuserProfile": "Superelliptical",
        "inletMach": 0.16,
        "inletTemperatureK": 2350.0,
        "inletPressureBar": 20.0,
    },
]

MESHES = [
    {"name": "low", "nx": 80, "ny": 32},
    {"name": "medium", "nx": 160, "ny": 64},
]


def main():
    fixed_solver = solver_adapter._load_fixed_solver()
    baseline_current = current_solver.UNITY_FIXED.copy()
    baseline_fixed = fixed_solver.UNITY_FIXED.copy()

    geometry_rows = geometry_comparison(fixed_solver)
    write_csv(OUT_DIR / "geometry_comparison.csv", geometry_rows)

    result_rows = []
    profile_rows = []
    conservation_rows = []
    throat_rows = []
    isentropic_rows = []

    try:
        for case in CASES:
            for mesh in MESHES:
                if mesh["name"] == "medium" and case["name"] != "B_representative":
                    continue

                current_response, current_runtime = run_solver(
                    "current", case, mesh, current_solver, fixed_solver)
                fixed_response, fixed_runtime = run_solver(
                    "fixed", case, mesh, current_solver, fixed_solver)

                result_rows.append(summary_row("current", case, mesh, current_response, current_runtime))
                result_rows.append(summary_row("fixed", case, mesh, fixed_response, fixed_runtime))

                if current_response.get("success") and fixed_response.get("success"):
                    profile_rows.extend(axial_profile_rows(case, mesh, current_response, fixed_response))
                    conservation_rows.append(conservation_row("current", case, mesh, current_response, axisymmetric=False))
                    conservation_rows.append(conservation_row("fixed", case, mesh, fixed_response, axisymmetric=True))
                    throat_rows.append(throat_row("current", case, mesh, current_response, axisymmetric=False))
                    throat_rows.append(throat_row("fixed", case, mesh, fixed_response, axisymmetric=True))
                    isentropic_rows.append(isentropic_row("current", case, mesh, current_response, axisymmetric=False))
                    isentropic_rows.append(isentropic_row("fixed", case, mesh, fixed_response, axisymmetric=True))
    finally:
        current_solver.UNITY_FIXED.clear()
        current_solver.UNITY_FIXED.update(baseline_current)
        fixed_solver.UNITY_FIXED.clear()
        fixed_solver.UNITY_FIXED.update(baseline_fixed)

    write_csv(OUT_DIR / "runtime_summary.csv", result_rows)
    write_csv(OUT_DIR / "axial_profile_errors.csv", profile_rows)
    write_csv(OUT_DIR / "conservation_summary.csv", conservation_rows)
    write_csv(OUT_DIR / "throat_summary.csv", throat_rows)
    write_csv(OUT_DIR / "isentropic_reference.csv", isentropic_rows)

    report = build_report(
        geometry_rows,
        result_rows,
        profile_rows,
        conservation_rows,
        throat_rows,
        isentropic_rows,
    )
    (OUT_DIR / "comparison_summary.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report["headline"], indent=2))


def run_solver(mode, case, mesh, current_solver_module, fixed_solver_module):
    current_solver_module.UNITY_FIXED["nx"] = mesh["nx"]
    current_solver_module.UNITY_FIXED["ny"] = mesh["ny"]
    fixed_solver_module.UNITY_FIXED["nz"] = mesh["nx"]
    fixed_solver_module.UNITY_FIXED["nr_axisymmetric"] = max(1, mesh["ny"] // 2)

    start = time.perf_counter()
    with contextlib.redirect_stdout(io.StringIO()):
        if mode == "fixed":
            response = fixed_solver_module.solve_unity_case_fixed(
                case["outletDiameter"],
                case["diffuserLength"],
                case["diffuserProfile"],
                case["inletMach"],
                case["inletTemperatureK"],
                case["inletPressureBar"],
            )
        else:
            response = solver_adapter.solve_unity_case(case, mode)
    return response, time.perf_counter() - start


def geometry_comparison(fixed_solver):
    rows = []
    for profile in ("Superelliptical", "Cosine", "Conical"):
        case = {
            "outletDiameter": 8.9,
            "diffuserLength": 35.0,
            "diffuserProfile": profile,
            "inletMach": 0.16,
            "inletTemperatureK": 2350.0,
            "inletPressureBar": 20.0,
        }
        cur_profile = current_solver.UNITY_PROFILE_MAP[profile]
        fix_profile = fixed_solver.UNITY_PROFILE_MAP[profile]
        cur_mesh = current_solver.NozzleMesh(
            Nx=400,
            Ny=8,
            Lc=current_solver.UNITY_FIXED["L_conv"],
            Ld=case["diffuserLength"],
            h_in=0.5 * current_solver.UNITY_FIXED["D_inlet"],
            h_t=0.5 * current_solver.UNITY_FIXED["D_throat"],
            h_e=0.5 * case["outletDiameter"],
            cluster_throat=current_solver.UNITY_FIXED["cluster"],
            profile=cur_profile,
        )
        fix_mesh = fixed_solver.Mesh(
            nz_noz=400,
            nr=4,
            nz_plume=0,
            Lc=fixed_solver.UNITY_FIXED["L_conv"],
            Ld=case["diffuserLength"],
            r_in=0.5 * fixed_solver.UNITY_FIXED["D_inlet"],
            r_t=0.5 * fixed_solver.UNITY_FIXED["D_throat"],
            r_e=0.5 * case["outletDiameter"],
            profile=fix_profile,
            cluster=fixed_solver.UNITY_FIXED["cluster"],
            axisym=True,
        )
        x_common = np.linspace(-current_solver.UNITY_FIXED["L_conv"], case["diffuserLength"], 1001)
        h_current = np.interp(x_common, cur_mesh.xn, cur_mesh.hn)
        h_fixed = np.interp(x_common, fix_mesh.zn, fix_mesh.hn)
        diff = h_current - h_fixed
        rows.append({
            "profile": profile,
            "currentSolverProfile": cur_profile,
            "fixedSolverProfile": fix_profile,
            "maxAbsWallDifference": float(np.max(np.abs(diff))),
            "rmsWallDifference": float(np.sqrt(np.mean(diff * diff))),
            "currentThroatX": float(cur_mesh.xn[np.argmin(cur_mesh.hn)]),
            "fixedThroatX": float(fix_mesh.zn[np.argmin(fix_mesh.hn)]),
            "throatLocationDifference": float(cur_mesh.xn[np.argmin(cur_mesh.hn)] - fix_mesh.zn[np.argmin(fix_mesh.hn)]),
            "currentOutletRadius": float(cur_mesh.hn[-1]),
            "fixedOutletRadius": float(fix_mesh.hn[fix_mesh.lip + 1]),
            "outletRadiusDifference": float(cur_mesh.hn[-1] - fix_mesh.hn[fix_mesh.lip + 1]),
        })
    return rows


def summary_row(mode, case, mesh, response, runtime):
    summary = response.get("summary", {})
    metadata = response.get("metadata", {})
    return {
        "case": case["name"],
        "profile": case["diffuserProfile"],
        "mesh": mesh["name"],
        "solver": mode,
        "success": response.get("success"),
        "runtimeSeconds": runtime,
        "metadataRuntimeSeconds": metadata.get("runtimeSeconds"),
        "iterations": metadata.get("iterations"),
        "converged": metadata.get("converged"),
        "relativeResidual": metadata.get("relativeResidual"),
        "pointCount": len(response.get("points", [])),
        "exitMach": summary.get("exitMach"),
        "exitMachAxis": summary.get("exitMachAxis"),
        "maxMach": summary.get("maxMach"),
        "minMach": summary.get("minMach"),
        "minPressure": summary.get("minPressure"),
        "maxPressure": summary.get("maxPressure"),
        "maxTemperature": summary.get("maxTemperature"),
        "minTemperature": summary.get("minTemperature"),
        "massFlowInlet": summary.get("massFlowInlet"),
        "massFlowExit": summary.get("massFlowExit"),
        "error": response.get("error"),
    }


def axial_profile_rows(case, mesh, current_response, fixed_response):
    rows = []
    current_profiles = centerline_profiles(current_response)
    fixed_profiles = centerline_profiles(fixed_response)
    for field in ("mach", "pressure", "temperature", "density", "velocityX"):
        cur = np.interp(COMMON_X, current_profiles["xnorm"], current_profiles[field])
        fix = np.interp(COMMON_X, fixed_profiles["xnorm"], fixed_profiles[field])
        diff = cur - fix
        idx = int(np.argmax(np.abs(diff)))
        rows.append({
            "case": case["name"],
            "profile": case["diffuserProfile"],
            "mesh": mesh["name"],
            "field": field,
            "meanAbsError": float(np.mean(np.abs(diff))),
            "rmse": float(np.sqrt(np.mean(diff * diff))),
            "maxAbsDifference": float(np.max(np.abs(diff))),
            "maxDifferenceXNorm": float(COMMON_X[idx]),
            "largestDisagreementRegion": region_name(COMMON_X[idx]),
        })
    return rows


def centerline_profiles(response):
    stations = group_by_x(response.get("points", []))
    xs = []
    values = {key: [] for key in ("mach", "pressure", "temperature", "density", "velocityX")}
    for x, pts in stations:
        point = min(pts, key=lambda p: abs(p["y"]))
        xs.append(x)
        for key in values:
            values[key].append(point[key])
    xs = np.array(xs)
    xnorm = (xs - xs.min()) / max(xs.max() - xs.min(), 1e-30)
    result = {"x": xs, "xnorm": xnorm}
    for key, vals in values.items():
        result[key] = np.array(vals, dtype=float)
    return result


def conservation_row(mode, case, mesh, response, axisymmetric):
    stations = group_by_x(response.get("points", []))
    flows = []
    for _, pts in stations:
        pts = sorted(pts, key=lambda p: p["y"])
        if axisymmetric:
            pos = [p for p in pts if p["y"] > 0.0]
            if len(pos) < 2:
                continue
            y = np.array([p["y"] for p in pos])
            flux = np.array([p["density"] * p["velocityX"] * 2.0 * math.pi * abs(p["y"]) for p in pos])
        else:
            y = np.array([p["y"] for p in pts])
            flux = np.array([p["density"] * p["velocityX"] for p in pts])
        flows.append(float(np.trapezoid(flux, y)))
    flows = np.array(flows)
    if flows.size == 0:
        return {"case": case["name"], "mesh": mesh["name"], "solver": mode, "massFlowVariationPercent": None}
    mean = float(np.mean(np.abs(flows)))
    variation = float((np.max(flows) - np.min(flows)) / max(mean, 1e-30) * 100.0)
    return {
        "case": case["name"],
        "profile": case["diffuserProfile"],
        "mesh": mesh["name"],
        "solver": mode,
        "massFlowMin": float(np.min(flows)),
        "massFlowMax": float(np.max(flows)),
        "massFlowMean": float(np.mean(flows)),
        "massFlowVariationPercent": variation,
        "positivePressure": all(p["pressure"] > 0.0 for p in response.get("points", [])),
        "positiveDensity": all(p["density"] > 0.0 for p in response.get("points", [])),
    }


def throat_row(mode, case, mesh, response, axisymmetric):
    stations = group_by_x(response.get("points", []))
    throat = min(stations, key=lambda item: max(abs(p["y"]) for p in item[1]))
    x, pts = throat
    center = min(pts, key=lambda p: abs(p["y"]))
    return {
        "case": case["name"],
        "profile": case["diffuserProfile"],
        "mesh": mesh["name"],
        "solver": mode,
        "throatX": x,
        "throatMachCenterline": center["mach"],
        "throatPressureCenterline": center["pressure"],
        "throatTemperatureCenterline": center["temperature"],
        "chokedApprox": abs(center["mach"] - 1.0) < 0.15,
    }


def isentropic_row(mode, case, mesh, response, axisymmetric):
    profiles = centerline_profiles(response)
    gamma = 1.4
    area_exit = area_ratio(case["outletDiameter"], axisymmetric)
    exit_mach_ref = mach_from_area(area_exit, gamma)
    solver_exit_mach = float(profiles["mach"][-1])
    p0 = case["inletPressureBar"] * 1.0e5
    t0 = case["inletTemperatureK"]
    p_ref = p0 * p_over_p0(exit_mach_ref, gamma)
    t_ref = t0 * t_over_t0(exit_mach_ref, gamma)
    return {
        "case": case["name"],
        "profile": case["diffuserProfile"],
        "mesh": mesh["name"],
        "solver": mode,
        "areaRatioUsed": area_exit,
        "isentropicExitMach": exit_mach_ref,
        "solverExitCenterlineMach": solver_exit_mach,
        "exitMachDifference": solver_exit_mach - exit_mach_ref,
        "isentropicExitPressure": p_ref,
        "solverExitCenterlinePressure": float(profiles["pressure"][-1]),
        "isentropicExitTemperature": t_ref,
        "solverExitCenterlineTemperature": float(profiles["temperature"][-1]),
    }


def group_by_x(points):
    sorted_points = sorted(points, key=lambda p: (p["x"], p["y"]))
    groups = []
    current_x = None
    current = []
    tol = 1e-7
    for point in sorted_points:
        x = point["x"]
        if current_x is None or abs(x - current_x) <= tol:
            current.append(point)
            if current_x is None:
                current_x = x
        else:
            groups.append((float(np.mean([p["x"] for p in current])), current))
            current = [point]
            current_x = x
    if current:
        groups.append((float(np.mean([p["x"] for p in current])), current))
    return groups


def area_ratio(outlet_diameter, axisymmetric):
    throat_diameter = current_solver.UNITY_FIXED["D_throat"]
    ratio = outlet_diameter / throat_diameter
    return ratio * ratio if axisymmetric else ratio


def mach_from_area(area, gamma):
    if area <= 1.0:
        return 1.0
    lo, hi = 1.0 + 1e-9, 20.0
    for _ in range(200):
        mid = 0.5 * (lo + hi)
        value = current_solver.area_ratio(mid, gamma)
        if value < area:
            lo = mid
        else:
            hi = mid
    return 0.5 * (lo + hi)


def p_over_p0(mach, gamma):
    return (1.0 + 0.5 * (gamma - 1.0) * mach * mach) ** (-gamma / (gamma - 1.0))


def t_over_t0(mach, gamma):
    return (1.0 + 0.5 * (gamma - 1.0) * mach * mach) ** -1.0


def region_name(xnorm):
    if xnorm < 10.0 / 45.0:
        return "converging section"
    if xnorm < 0.35:
        return "throat / early diffuser"
    if xnorm < 0.75:
        return "diffuser"
    return "exit region"


def build_report(geometry_rows, result_rows, profile_rows, conservation_rows, throat_rows, isentropic_rows):
    representative = [
        row for row in result_rows
        if row["case"] == "B_representative" and row["mesh"] == "medium"
    ]
    headline = {
        "outputs": [
            "geometry_comparison.csv",
            "runtime_summary.csv",
            "axial_profile_errors.csv",
            "conservation_summary.csv",
            "throat_summary.csv",
            "isentropic_reference.csv",
        ],
        "representativeMedium": representative,
        "primaryDiagnosis": [
            "The solvers are not solving identical physical formulations: current is planar full-channel, fixed is axisymmetric.",
            "For identical diameters, fixed uses area ratio (D_exit/D_throat)^2 while current uses D_exit/D_throat.",
            "The live comparison uses supersonic/no-back-pressure outlet behavior in both modes; fixed has additional pressure-outlet capability, but it is not active in the Unity adapter.",
        ],
        "recommendation": "C - Keep current solver as production and fixed as experimental until a deliberate axisymmetric-vs-planar product decision and boundary-condition parity study are completed.",
    }
    return {
        "headline": headline,
        "geometryComparison": geometry_rows,
        "runtimeSummary": result_rows,
        "axialProfileErrors": profile_rows,
        "conservationSummary": conservation_rows,
        "throatSummary": throat_rows,
        "isentropicReference": isentropic_rows,
    }


def write_csv(path, rows):
    if not rows:
        path.write_text("", encoding="utf-8")
        return
    fields = list(rows[0].keys())
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


if __name__ == "__main__":
    main()
