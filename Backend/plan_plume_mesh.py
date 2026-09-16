#!/usr/bin/env python3
"""
plan_plume_mesh.py -- derive the staged mesh ladder for a plume-enabled run of
cd_nozzle_solver_v2.py from the case geometry, instead of copying numbers from
someone else's case.

The STAGING PATTERN generalises (coarse -> restart -> restart).  The NUMBERS do
not: npl, ny and nx are all tied to lengths and diameters, so a ladder that is
correct for one nozzle is wrong for the next one.

Three constraints fix the fine level:

  1. Jet-core resolution.  ny is shared between nozzle and plume, but in the
     plume those cells are stretched from the axis out to Hmax while the jet
     only occupies h_e.  Cells across the jet radius = ny * h_e / Hmax.
  2. Exit-lip isotropy.  The last nozzle cell dx0 should be about the same size
     as the transverse cell there, h_e/ny.  The lip is where the expansion fan
     is strongest and where the solver dies; a 10:1 cell there is asking for it.
  3. Plume growth.  The plume nodes are geometric with ratio q solved from
     dx0*(q^n - 1)/(q - 1) = Lp.  Too few cells for a long plume drives q up.
     Keep q < 1.10.

npl in particular CANNOT be scaled with the refinement ratio.  Lp is fixed by
the geometry while dx0 shrinks as nx grows, so npl must be re-solved at every
level.  That is the main thing this script does that hand-scaling gets wrong.

Usage
-----
  python3 plan_plume_mesh.py --axisym --profile super-ellipse \
      --d-throat 2 --d-exit 12 --d-inlet 6 --l-conv 10 --l-div 20 \
      --plume-factor 3

  add --emit to print the ready-to-run staged commands.
"""
import argparse, math, sys
import numpy as np

sys.argv_backup = list(sys.argv)
sys.argv = [sys.argv[0]]                      # keep the solver's argparse quiet
import cd_nozzle_solver_v2 as S
sys.argv = sys.argv_backup

GROWTH_MAX = 1.10


def build(nx, ny, npl, g):
    return S.Mesh(nx_noz=nx, ny=ny, nx_plume=npl,
                  Lc=g["Lc"], Ld=g["Ld"], Lp=g["Lp"],
                  h_in=g["h_in"], h_t=g["h_t"], h_e=g["h_e"], Hmax=g["Hmax"],
                  profile=g["profile"], cluster=g["cluster"],
                  axisym=g["axisym"], cluster_mode=g["cluster_mode"],
                  se_n=g["se_n"], se_p=g["se_p"], se_trunc=g["se_trunc"])


def last_nozzle_dx(nx, g):
    xn = S.Mesh._x_nodes(nx, g["Lc"], g["Ld"], g["cluster"], g["cluster_mode"])
    return float(xn[-1] - xn[-2])


def solve_npl(nx, ny, g, growth_max=GROWTH_MAX):
    """Smallest npl whose plume growth ratio is under growth_max.

    Feasibility is an INTERVAL, not a half-line: too few cells drives q above
    growth_max, too many drives the required q below the solver's bisection
    bracket (1.000001) and the mesh build raises.  So bisecting on "is it ok"
    lands in the upper infeasible region.  Invert the geometric sum instead:

        dx0 (q^n - 1)/(q - 1) = Lp    ->    n = ln(1 + (q-1) Lp/dx0) / ln q

    then verify against the real Mesh and nudge up if the rescale moved it.
    """
    dx0 = last_nozzle_dx(nx, g)
    q = growth_max
    n = int(math.ceil(math.log1p((q - 1.0) * g["Lp"] / dx0) / math.log(q)))
    n = max(n, 8)
    dx_max = g.get("dx_plume_max")
    for cand in range(n, n + 4000):           # verify, walk up if needed
        try:
            m = build(nx, ny, cand, g)
        except Exception:
            continue
        if m.plume_growth is None or m.plume_growth > growth_max:
            continue
        if dx_max is not None and m.plume_dx_last > dx_max:
            continue                          # smooth but useless far downstream
        return cand
    return None


def nx_for_lip_isotropy(ny, g, lo=24, hi=2000):
    """nx such that the last nozzle cell dx0 is closest to h_e/ny."""
    target = g["h_e"] / ny
    best, err = lo, float("inf")
    for n in range(lo, hi + 1):
        e = abs(last_nozzle_dx(n, g) - target)
        if e < err:
            best, err = n, e
        elif last_nozzle_dx(n, g) < target:
            break
    return best


def report(level, nx, ny, npl, g):
    m = build(nx, ny, npl, g)
    jet = ny * g["h_e"] / g["Hmax"]
    dxt = float(np.min(np.diff(m.xn[:nx + 1])))
    print(f"  {level:<7s} nx {nx:4d}  ny {ny:3d}  npl {npl:4d}   "
          f"cells {nx * ny + npl * ny:7d}   "
          f"growth {m.plume_growth:.4f}   "
          f"jet-core rows {jet:5.1f}   "
          f"dx_throat {dxt:.4g}   dx_lip {m.plume_dx_first:.4g}")
    return m


def main():
    a = argparse.ArgumentParser()
    a.add_argument("--d-throat", type=float, required=True)
    a.add_argument("--d-exit", type=float, required=True)
    a.add_argument("--d-inlet", type=float, required=True)
    a.add_argument("--l-conv", type=float, required=True)
    a.add_argument("--l-div", type=float, required=True)
    a.add_argument("--plume-factor", type=float, default=5.0)
    a.add_argument("--d-farfield", type=float, default=None)
    a.add_argument("--profile", default="cosine")
    a.add_argument("--cluster", type=float, default=2.2)
    a.add_argument("--cluster-mode", default="throat")
    a.add_argument("--axisym", action="store_true")
    a.add_argument("--se-n", type=float, default=3.0)
    a.add_argument("--se-p", type=float, default=2.0)
    a.add_argument("--se-trunc", type=float, default=1.0)
    a.add_argument("--jet-rows", type=float, default=24.0,
                   help="target transverse cells across the jet radius (fine level)")
    a.add_argument("--dx-plume-max", type=float, default=None,
                   help="largest allowed plume cell (default D_exit/4). The "
                        "growth limit alone keeps the mesh smooth but lets the "
                        "far cells grow until they resolve nothing.")
    a.add_argument("--levels", type=int, default=3)
    a.add_argument("--ratio", type=float, default=math.sqrt(2.0))
    a.add_argument("--emit", action="store_true")
    args = a.parse_args()

    Lp = args.plume_factor * args.l_div
    Hmax = (0.5 * args.d_farfield if args.d_farfield else
            max(args.d_exit, 0.5 * args.d_exit + 0.12 * Lp))
    g = dict(Lc=args.l_conv, Ld=args.l_div, Lp=Lp,
             h_in=0.5 * args.d_inlet, h_t=0.5 * args.d_throat,
             h_e=0.5 * args.d_exit, Hmax=Hmax, profile=args.profile,
             cluster=args.cluster, cluster_mode=args.cluster_mode,
             axisym=args.axisym, se_n=args.se_n, se_p=args.se_p,
             se_trunc=args.se_trunc,
             dx_plume_max=(args.dx_plume_max if args.dx_plume_max
                           else 0.25 * args.d_exit))

    ny_f = int(math.ceil(args.jet_rows * Hmax / g["h_e"]))
    nx_f = nx_for_lip_isotropy(ny_f, g)
    npl_f = solve_npl(nx_f, ny_f, g)

    print(f"\n  Lp = {Lp:.4g}   Hmax = {Hmax:.4g}   h_e = {g['h_e']:.4g}"
          f"   (jet occupies {100 * g['h_e'] / Hmax:.1f}% of the transverse span)\n")

    levels, nx, ny = [], nx_f, ny_f
    for k in range(args.levels):
        levels.append((nx, ny))
        nx = max(24, int(round(nx / args.ratio)))
        ny = max(12, int(round(ny / args.ratio)))
    levels.reverse()

    names = ["coarse", "medium", "fine", "finer", "finest"]
    plan = []
    for k, (nx, ny) in enumerate(levels):
        npl = solve_npl(nx, ny, g)
        if npl is None:
            print(f"  level {k}: no npl under growth {GROWTH_MAX} -- "
                  f"reduce --plume-factor or raise nx")
            continue
        report(names[min(k, len(names) - 1)], nx, ny, npl, g)
        plan.append((nx, ny, npl))

    print("\n  npl is re-solved per level, NOT scaled: "
          + " -> ".join(str(p[2]) for p in plan)
          + f"   (scaling by {args.ratio:.3f} would have given "
          + " -> ".join(str(int(round(plan[0][2] * args.ratio ** k)))
                        for k in range(len(plan))) + ")")

    if args.emit:
        print("\n  --- staged commands ---")
        cfl = [0.15, 0.30, 0.30, 0.35, 0.35]
        for k, (nx, ny, npl) in enumerate(plan):
            extra = ("--max-iter 400 --no-plot" if k == 0 else
                     "--max-iter 200000 --time-limit 1200"
                     + ("" if k == len(plan) - 1 else " --no-plot"))
            rs = "" if k == 0 else "--restart "
            print(f"  python3 cd_nozzle_solver_v2.py $CASE {rs}"
                  f"--nx {nx} --ny {ny} --npl {npl} "
                  f"--cfl {cfl[min(k, 4)]} {extra} --out run.png")
        print("  (stage 0 is the coarse level at low CFL; re-run it at "
              "--cfl 0.30 --restart before moving up)")


if __name__ == "__main__":
    main()
