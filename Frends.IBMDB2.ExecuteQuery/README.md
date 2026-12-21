# Frends.IBMDB2.ExecuteQuery

Frends Task for executing queries in IBMDB2 database.

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](https://opensource.org/licenses/MIT)
[![Build](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml/badge.svg)](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml)
![Coverage](https://app-github-custom-badges.azurewebsites.net/Badge?key=FrendsPlatform/Frends.IBMDB2/Frends.IBMDB2.ExecuteQuery|main)

## Installing

You can install the Task via frends UI Task View.

### Native libraries (IBM Db2 clidriver)

The IBM Db2 clidriver (taken unchanged from the `Net.IBM.Data.Db2` / `Net.IBM.Data.Db2-lnx` NuGet packages, v11.5.9) and the matching managed `IBM.Data.Db2` drivers for both platforms are kept in the `binaries` folder.

- **Windows agents:** nothing to install. The Windows clidriver is packed as `runtimes/win-x64/native/clidriver-win-x64.zip`. At runtime the Task extracts it once and loads the driver from the first location where it can be loaded: `<Task folder>\db2-clidriver`, `<Agent folder>\db2-clidriver`, `%ProgramData%\frends-db2-clidriver` and finally `%TEMP%\frends-db2-clidriver`. If none works, the error lists the reason for each location. The Microsoft Visual C++ 2013 runtime DLLs are bundled.
- **Linux agents:** the native libraries must be installed once per agent, because the agent doesn't search `runtimes/` for native libraries. Copy `binaries/linux_install_db2_deps.sh` and the `binaries/linux-x64` folder (it contains `clidriver`) to the agent host (keep them side by side) and run as root:

  ```bash
  sudo bash linux_install_db2_deps.sh
  ```

  The script copies the libraries to `/opt/frends-db2-clidriver`, links `/var/buildTransitive/clidriver` to it (a location the IBM driver looks for when the agent runs from `/var/lib/...`), sets `LD_LIBRARY_PATH` for `frends-agent` in a systemd drop-in (`/etc/systemd/system/frends-agent.service.d/frends-db2.conf`) and restarts the agent. The restart is needed because `LD_LIBRARY_PATH` is read only when the process starts.

  The script also installs the system package `libxml2` (required by the driver) if it's missing. If the agent's data directory isn't under `/var/lib`, the link has to point to `<path before the first "/lib">/buildTransitive/clidriver` instead. Only one `LD_LIBRARY_PATH` setting is applied to the service, so if other tasks (e.g. SAP) set it in another drop-in, combine the paths in one `Environment` line.

## Building

### Clone a copy of the repository

`git clone https://github.com/FrendsPlatform/Frends.IBMDB2.git`

### Build the project

`dotnet build`

### Run tests

Create a simple DB2 server to docker

`docker run -h db2server --name db2server --restart=always --detach --privileged=true -p  50000:50000 --env-file ./Frends.IBMDB2.ExecuteQuery.Tests/lib/env_list.txt -v $PWD:/database icr.io/db2_community/db2`

Run the tests

`dotnet test`

The tests use the Linux IBM Db2 driver, so they run on Linux. On Linux (with `libxml2` installed and `LD_LIBRARY_PATH` pointing to `Frends.IBMDB2.ExecuteQuery/binaries/linux-x64/clidriver/lib`) use `dotnet test` as above.

#### Running the tests on Windows (Docker)

Run these in PowerShell from the repository folder `Frends.IBMDB2.ExecuteQuery` (the one containing the `.sln`).

1. Start the Db2 container and wait until `docker logs` shows `Setup has completed` (takes a few minutes):

   ```powershell
   docker run -h db2server --name db2server --detach --privileged=true -p 50000:50000 `
     --env-file .\Frends.IBMDB2.ExecuteQuery.Tests\lib\env_list.txt icr.io/db2_community/db2
   docker logs -f db2server
   ```

2. Run the tests in a Linux .NET SDK container that shares the Db2 container's network, so `localhost:50000` works. The repository is copied inside the container, so Windows `bin` and `obj` folders are not touched:

   ```powershell
   docker run --rm --network container:db2server `
     -v "${PWD}:/src" `
     -e LD_LIBRARY_PATH=/src/Frends.IBMDB2.ExecuteQuery/binaries/linux-x64/clidriver/lib `
     mcr.microsoft.com/dotnet/sdk:8.0 bash -c `
     "apt-get update -qq && apt-get install -y -qq libxml2 >/dev/null && cp -r /src /w && cd /w && rm -rf */bin */obj && dotnet test Frends.IBMDB2.ExecuteQuery.Tests -c Release"
   ```

3. Remove the Db2 container when done:

   ```powershell
   docker rm -f db2server
   ```
### Create a NuGet package

`dotnet pack --configuration Release`

### Third-party licenses

StyleCop.Analyzer version (unmodified version 1.1.118) used to analyze code uses Apache-2.0 license, full text and source code can be found in [StyleCopAnalyzers GitHub](https://github.com/DotNetAnalyzers/StyleCopAnalyzers/blob/master/README.md)
