# Operating System Simulator (01)

A toy operating-system simulator with a cooperative scheduler, process table, syscalls, and an in-memory virtual filesystem.

## Project info
- **Author:** bs21082010
- **Project ID:** 01-os
- **Category:** University-grade mini systems project
- **Language:** C# / .NET 10

## GitHub repository
https://github.com/bs21082010/bs21082010-01-os

## Repository structure
- Source code: `Program.cs`, `Project.csproj`
- `run.sh` / `test.sh` — executable entrypoints
- `Makefile` — `make build`, `make run`, `make test`, `make clean`
- `docs/REPORT.md` — design report (problem, design, testing)
- `tests/test_smoke.sh` — automated smoke test

## How to run
```sh
./run.sh
```

## How to test
```sh
./test.sh
# or
make test
```

## Requirements
- .NET 10 SDK

## Notes
- Educational implementation focused on clarity and core concepts.
- See `docs/REPORT.md` for architecture, limitations, and future work.
