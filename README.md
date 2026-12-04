# NozzleViz

NozzleViz is a Unity application for designing a nozzle profile and inspecting simulated flow. Change the geometry to see the contour update in real time. In the later team build, submit a simulation or open a saved result to explore the flow in 2D and 3D.

**This repository** contains my Unity geometry prototype. **[The integrated team build](https://github.com/HemanthN26/Team-NozzleViz/tree/hemanth-new)** connects the Unity interface to the Python CFD backend.

## My contribution

I built the Unity/C# geometry editor and simulation setup workflow. In the team build, I worked on the FastAPI integration, saved result loading, and cell based visualization. My focus was making a solver result inspectable: a user can switch from Mach number to temperature, compare runs on the same colour scale, and select a cell to read its values.

The CEE team developed the CFD solver and numerical methods. My work focused on the application and on preserving the solver data as it moved from Python into Unity.

## Geometry prototype · this repository

The editor generates the nozzle contour at runtime from its inlet, throat, and outlet diameters and its converging and diverging lengths. Users can switch between superelliptical, elliptical, inverse-sine, and cubic Hermite profiles and see how the throat and exit shapes change before proceeding to flow setup.

### Geometry walkthrough

https://github.com/user-attachments/assets/7f717759-a220-4424-ae48-07f61f91f98a

## From solver output to an interactive result · team build

![Mach number through a cosine-profile nozzle and its downstream computational domain. The dashed line marks the nozzle exit.](docs/nozzleviz-preview.png)

*Mach number plotted from a saved nitrogen case. The run reached the visualization threshold at a relative residual of 0.002996; it was not classified as fully converged.*

- **Overview:** Inspect Mach number, pressure, temperature, velocity, or density. A shared colour range lets the same colour represent the same value across different runs.
- **3D View:** Rotate and cut through the revolved field, then hover to inspect the underlying cell. The 3D geometry represents a planar CFD result; it is not a separate 3D simulation.
- **Flow View:** Follow visual tracers driven by the saved velocity field to see flow direction through the nozzle and downstream.
- **Saved results:** Reopen a completed case without rerunning the solver.

### How I checked the data path

Across three saved cases, nitrogen, water vapour, and methane, we reconstructed the display fields from the solver checkpoints and compared them with the values exported for Unity. Each case contained all **17,700 expected cells**, with unique cell IDs and **zero numerical difference** for the scalar values checked. This verifies the data export, not the physical accuracy of the CFD solution.

## Run the geometry prototype

1. Clone or download this repository.
2. In Unity Hub, add the project folder containing `Assets`, `Packages`, and `ProjectSettings`.
3. Open it with the Unity Editor version listed in `ProjectSettings/ProjectVersion.txt`.

The geometry prototype does not require the Python backend. For simulation submission and saved CFD results, use the [integrated team build](https://github.com/HemanthN26/Team-NozzleViz/tree/hemanth-new).

<details>
<summary>Prototype screenshot: flow initialization</summary>

<img width="1184" height="761" alt="Unity flow initialization dialog shown after nozzle geometry setup" src="https://github.com/user-attachments/assets/8853ec9e-a376-4719-92cb-0da149f83027" />

</details>

**Technologies:** Unity 6 · C# · Unity UI · TextMeshPro · procedural mesh generation · Python · FastAPI
