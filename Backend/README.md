# NozzleViz Backend

FastAPI wrapper for the final V2 CFD solver.

The only active solver is:

```text
Backend/cd_nozzle_solver_v2.py
```

## Setup

```bash
cd Backend
python -m venv .venv
.venv\Scripts\activate
python -m pip install -r requirements.txt
```

## Start Server

```bash
python -m uvicorn app:app --host 127.0.0.1 --port 8000
```

## Health Check

```bash
curl http://127.0.0.1:8000/health
```

Expected:

```json
{
  "status": "ok",
  "solverAvailable": true,
  "solverMode": "v2"
}
```

## Solve Endpoint

Unity URL:

```text
http://127.0.0.1:8000/solve
```

Sample request:

```json
{
  "outletDiameter": 8.9,
  "diffuserLength": 35.0,
  "diffuserProfile": "Cosine",
  "inletTemperatureK": 2350.0,
  "inletPressureBar": 20.0
}
```

PowerShell test using the same endpoint Unity calls:

```powershell
$body = @{
  outletDiameter = 8.9
  diffuserLength = 35.0
  diffuserProfile = "Cosine"
  inletTemperatureK = 2350.0
  inletPressureBar = 20.0
} | ConvertTo-Json

Invoke-RestMethod `
  -Uri "http://127.0.0.1:8000/solve" `
  -Method Post `
  -ContentType "application/json" `
  -Body $body `
  -TimeoutSec 120
```

## Contract

- Supported `diffuserProfile` values are `Superelliptical`, `Cosine`, and `Conical`.
- Unity `Superelliptical` maps to V2 `super-ellipse`.
- Unity `Cosine` maps to V2 `cosine`.
- Unity `Conical` maps to V2 `conical`.
- `inletPressureBar` is total/stagnation pressure and maps to V2 `p0`.
- `inletTemperatureK` is total/stagnation temperature and maps to V2 `T0`.
- V2 uses its characteristic stagnation inlet; `inletMach` is no longer a Unity input.
- The Unity integration runs V2 with `axisym=True` and `plume=False`.
- Temporary fixed geometry is centralized in `nozzleviz_solver_config.py` as `D_inlet=6`, `D_throat=2`, and `L_conv=10`.
