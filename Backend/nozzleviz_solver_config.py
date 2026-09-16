"""Shared NozzleViz backend solver configuration."""

# CEE V2 default geometry values that are not exposed as Unity controls.
# Keep these synchronized from cd_nozzle_solver_v2.DEFAULT_GEOM at runtime.
CEE_FIXED_GEOMETRY_KEYS = ("D_inlet", "D_throat", "L_conv")

V2_NUMERICS = {
    "nx": 160,
    "ny": 64,
    "order": 1,
    "cfl": 0.4,
    "max_iter": 12000,
    "tol": 0.000001,
    "irs_eps": 0.6,
    "irs_passes": 2,
    "log_every": 1000,
    "cluster": 2.2,
    "cluster_mode": "throat",
}

V2_PLUME = {
    "plume_enabled": True,
    "nx_plume": 64,
    "plume_factor": 4.0,
    "p_amb": 101325.0,
    "T_amb": 300.0,
}

V2_STAGED_PLUME_PLANNER = {
    "jet_rows": 24.0,
    "levels": 3,
    "refinement_ratio": 2.0 ** 0.5,
    "growth_max": 1.10,
    "dx_plume_max": None,
    "interactive_enabled": True,
    "interactive_coarse_total_cells": 12000,
    "interactive_medium_total_cells": None,
    "interactive_fine_total_cells": 30000,
    "interactive_coarse_jet_rows": 25.0,
    "interactive_medium_jet_rows": None,
    "interactive_fine_jet_rows": 40.0,
}

V2_STAGED_PLUME_STAGE_CONTROLS = {
    "stage0": {"cfl": 0.15, "max_iter": 400, "wall_limit": None, "tol": 0.0001},
    "coarse_restart": {"cfl": 0.30, "max_iter": 200000, "wall_limit": 900.0, "tol": 0.001},
    "refined": {"cfl": 0.30, "max_iter": 200000, "wall_limit": 1400.0, "tol": 0.001},
    "final": {"cfl": 0.35, "max_iter": 200000, "wall_limit": 2600.0, "tol": 0.001},
}

V2_STAGED_PLUME_COMMON = {
    "tol": 0.001,
    "log_every": 100000,
    "shock_sp_min": 0.035,
    "plume_initial_state": "ambient",
    "allow_finite_nonconverged_visualization": True,
    "enable_fine_refinement": False,
    "true_convergence_tolerance": 0.001,
    "coarse_to_fine_transfer_threshold": 0.003,
    "visualization_residual_threshold": 0.003,
    "residual_sample_interval": 250,
}

V2_RUNTIME_RUN_DIR_NAME = "runtime_runs"

UNITY_PROFILE_TO_V2 = {
    "Ellipse": "ellipse",
    "Superelliptical": "super-ellipse",
    "Cosine": "cosine",
    "Conical": "conical",
}

SUPER_ELLIPSE = {
    "se_n": 3.0,
    "se_p": 2.0,
    "se_trunc": 0.980,
}
