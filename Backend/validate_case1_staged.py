import argparse
import json
import logging

import solver_adapter


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Temporary backend-only Case 1 staged CFD validation harness."
    )
    parser.add_argument("--run-id", default=None, help="Optional request-local run id.")
    parser.add_argument(
        "--execute",
        action="store_true",
        help="Run CEE V2 march(). Omit for a dry-run that only validates planning/orchestration.",
    )
    args = parser.parse_args()

    logging.basicConfig(level=logging.INFO, format="%(message)s")
    result = solver_adapter.solve_case1_validation(
        run_id=args.run_id,
        dry_run=not args.execute,
    )
    print(json.dumps(result, indent=2, default=str))
    return 0 if result.get("success") else 1


if __name__ == "__main__":
    raise SystemExit(main())
