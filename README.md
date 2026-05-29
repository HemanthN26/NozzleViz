# NozzleViz

Interactive procedural nozzle visualization and simulation onboarding workflow developed in Unity.

---

## Overview

NozzleViz is a Unity engineering visualization system designed for interactive nozzle geometry configuration and simulation workflow initialization.

The project enables real-time procedural nozzle contour generation using user controlled engineering parameters such as:

* Inlet Diameter
* Throat Diameter
* Outlet Diameter
* Converging Length
* Diverging Length

The system dynamically updates procedural geometry and engineering metrics in real time while supporting contour profile selection and multi step simulation onboarding workflows.

This project is being developed as part of a collaborative engineering visualization workflow intended for future CFD dataset integration and simulation based visualization systems.

---

## Features

* Procedural nozzle contour generation
* Real-time geometry parameter updates
* Interactive engineering parameter controls
* Contour/profile interpolation system
* Engineering summary metrics
* Multi step simulation onboarding workflow
* Flow regime selection system
* Runtime UI simulation initialization
* Modular Unity architecture

---

## Screenshots

### Geometry Configuration and Visualization



https://github.com/user-attachments/assets/7f717759-a220-4424-ae48-07f61f91f98a



### Flow Initialization Popup

<img width="1184" height="761" alt="image" src="https://github.com/user-attachments/assets/8853ec9e-a376-4719-92cb-0da149f83027" />



---

## Workflow

Geometry Setup
- Flow Initialization
- Simulation Overview

---

## Current Implementation

The current implementation focuses on:

* Interactive procedural geometry rendering
* Runtime parameter-driven visualization
* Engineering UI workflows
* Simulation onboarding architecture
* Modular frontend system design

The next integration phase connects Unity runtime parameters with CEE provided engineering/CFD datasets for dynamic visualization updates and simulation data mapping.

---

## Procedural Geometry System

The nozzle contour is generated procedurally at runtime using custom Unity mesh rendering techniques.

The system dynamically computes:

* top contour curves
* bottom contour curves
* throat transitions
* profile interpolation

Supported contour profiles currently include:

* Super Elliptical
* Elliptical
* Inverse Sin
* Cubic Hermite

---

## Technologies Used

* Unity 6
* C#
* Unity UI
* TextMeshPro
* Procedural Mesh Rendering
* ShaderLab / HLSL

---

## Collaboration

This project is being developed as part of a collaborative engineering visualization workflow involving procedural geometry systems, simulation onboarding architecture, and future CFD dataset integration in collaboration with the CEE research workflow.

---

## Contribution

Current contributions include:

* Interactive Unity UI workflow design
* Procedural nozzle contour rendering
* Runtime geometry parameter systems
* Simulation onboarding workflow
* Engineering summary visualization
* Frontend visualization architecture

---

## Future Work

Planned future extensions include:

* CFD dataset integration
* Mach number visualization
* Pressure/temperature graph visualization
* Runtime dataset mapping
* Flow animation systems
* 3D nozzle visualization
* VR interaction workflows

