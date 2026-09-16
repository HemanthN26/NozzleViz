from fastapi.testclient import TestClient
import numpy as np
from pathlib import Path

import solver_adapter
from app import app


client = TestClient(app)


def test_health():
    response = client.get("/health")

    assert response.status_code == 200
    payload = response.json()
    assert payload["status"] == "ok"
    assert payload["solverAvailable"] is True
    assert payload["solverMode"] == "v2"


def test_solve_validation_invalid_request():
    response = client.post(
        "/solve",
        json={
            "outletDiameter": 2.0,
            "diffuserLength": 35.0,
            "diffuserProfile": "Cosine",
            "inletTemperatureK": 2350.0,
            "inletPressureBar": 20.0,
        },
    )

    assert response.status_code == 422


def test_adapter_v2_profile_contract_and_lightweight_response(monkeypatch):
    monkeypatch.setitem(solver_adapter.V2_NUMERICS, "nx", 8)
    monkeypatch.setitem(solver_adapter.V2_NUMERICS, "ny", 4)
    monkeypatch.setitem(solver_adapter.V2_NUMERICS, "max_iter", 2)
    monkeypatch.setitem(solver_adapter.V2_NUMERICS, "log_every", 10000)

    for profile in ("Superelliptical", "Cosine", "Conical"):
        response = solver_adapter.solve_unity_case({
            "outletDiameter": 8.9,
            "diffuserLength": 35.0,
            "diffuserProfile": profile,
            "inletTemperatureK": 2350.0,
            "inletPressureBar": 20.0,
        })

        assert response["success"] is True
        assert response["input"]["diffuserProfile"] == profile
        assert response["metadata"]["solver"] == "v2"
        assert response["metadata"]["ny"] == 4
        assert response["metadata"]["solverProfile"] in ("super-ellipse", "cosine", "conical")
        assert len(response["points"]) == 32
        point = response["points"][0]
        for key in ("x", "y", "mach", "pressure", "temperature", "density", "velocityX", "velocityY", "speed"):
            assert key in point
            assert point[key] == point[key]


def test_cee_mesh_block_preserves_solver_cell_identity_and_nodes():
    class FakeMesh:
        nx = 3
        ny = 2
        nx_noz = 2
        nx_plume = 1
        axisym = True

    mesh = FakeMesh()
    mesh.Xn = np.array(
        [
            [0.0, 1.0, 2.0, 3.0],
            [0.0, 1.0, 2.0, 3.0],
            [0.0, 1.0, 2.0, 3.0],
        ],
        dtype=float,
    )
    mesh.Yn = np.array(
        [
            [0.0, 0.0, 0.0, 0.0],
            [0.5, 0.4, 0.6, 0.8],
            [1.0, 0.8, 1.2, 1.6],
        ],
        dtype=float,
    )
    mesh.cell_id = np.arange(mesh.ny * mesh.nx, dtype=int).reshape(mesh.ny, mesh.nx)
    mesh.plume_cols = np.array([False, False, True], dtype=bool)
    mesh.zone = np.array(
        [
            ["nozzle", "nozzle", "plume"],
            ["nozzle", "nozzle", "plume"],
        ],
        dtype=object,
    )

    mach = np.array([[1.1, 1.2, 1.3], [2.1, 2.2, 2.3]], dtype=float)
    pressure = mach + 10.0
    temperature = mach + 20.0
    velocity = mach + 30.0
    density = mach + 40.0
    block = solver_adapter._build_cee_mesh_block(
        mesh,
        {
            "M": mach,
            "p": pressure,
            "T": temperature,
            "V": velocity,
            "rho": density,
        },
    )

    assert block["nx"] == mesh.nx
    assert block["ny"] == mesh.ny
    assert block["nxNozzle"] == mesh.nx_noz
    assert block["nxPlume"] == mesh.nx_plume
    assert block["axisymmetric"] is True
    assert block["hasFullScalars"] is True
    assert len(block["nodeX"]) == (mesh.ny + 1) * (mesh.nx + 1)
    assert len(block["nodeY"]) == (mesh.ny + 1) * (mesh.nx + 1)
    assert len(block["cells"]) == mesh.ny * mesh.nx

    for cell in block["cells"]:
        i = cell["i"]
        j = cell["j"]
        assert cell["cellId"] == j * mesh.nx + i
        assert cell["mach"] == mach[j, i]
        assert cell["pressure"] == pressure[j, i]
        assert cell["temperature"] == temperature[j, i]
        assert cell["velocity"] == velocity[j, i]
        assert cell["density"] == density[j, i]
        assert cell["region"] == ("plume" if mesh.plume_cols[i] else "nozzle")


def test_production_plume_factor_is_four_l_div():
    assert solver_adapter.V2_PLUME["plume_factor"] == 4.0


def test_unity_exact_scalar_path_uses_cee_cells_without_sorting():
    repo_root = Path(__file__).resolve().parents[1]
    source = repo_root / "Assets" / "Scripts" / "CFD" / "CFDScalarFieldRenderer.cs"
    text = source.read_text(encoding="utf-8")
    start = text.index("private void GenerateExactCEEScalarMeshField()")
    end = text.index("private void BuildNozzleSolverMesh", start)
    body = text[start:end]

    assert ".Sort(" not in body
    assert "cell.cellId != cell.j * ceeMesh.nx + cell.i" in body
    assert "GetCEENodeIndex(ceeMesh, cell.j, cell.i)" in body
    assert "GetCEENodeIndex(ceeMesh, cell.j, cell.i + 1)" in body
    assert "GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i + 1)" in body
    assert "GetCEENodeIndex(ceeMesh, cell.j + 1, cell.i)" in body
    assert "GetCEEMeshCellScalar(cell, scalarField)" in body
