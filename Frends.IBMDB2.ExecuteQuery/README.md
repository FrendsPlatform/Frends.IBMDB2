# Frends.IBMDB2.ExecuteQuery

Frends Task for executing queries in IBMDB2 database.

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](https://opensource.org/licenses/MIT)
[![Build](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml/badge.svg)](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml)
![Coverage](https://app-github-custom-badges.azurewebsites.net/Badge?key=FrendsPlatform/Frends.IBMDB2/Frends.IBMDB2.ExecuteQuery|main)

## Installing

You can install the Task via frends UI Task View.

### Native libraries (IBM Db2 clidriver)

The IBM Db2 clidriver (taken unchanged from the `Net.IBM.Data.Db2` / `Net.IBM.Data.Db2-lnx` NuGet packages, v11.5.9) and the matching managed `IBM.Data.Db2` drivers for both platforms are kept in the `binaries` folder. Each platform is packed as one zip (`runtimes/<rid>/native/clidriver-<rid>.zip`). At runtime the Task extracts it once and loads the driver from the first location where it can be loaded: `<Task folder>/db2-clidriver`, `<Agent folder>/db2-clidriver`, the common application data folder (`%ProgramData%` on Windows) and finally the temp folder. If none works, the error lists the reason for each location.

- **Windows agents:** nothing to install. The Microsoft Visual C++ 2013 runtime DLLs are bundled.
- **Linux agents:** nothing to install from the Task, and no `LD_LIBRARY_PATH` or Agent restart is needed. The driver requires the system libraries `libxml2.so.2` and `libpam.so.0`, which most distributions already have. If they're missing, the Task error says so. Install them with your package manager or run the bundled script (from the Task package or `binaries/`) as root:

  ```bash
  sudo bash linux_install_db2_deps.sh
  ```

  Note that recent distributions (e.g. Ubuntu 25.10 and newer) no longer ship `libxml2.so.2`.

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
