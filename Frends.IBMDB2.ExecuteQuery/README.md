# Frends.IBMDB2.ExecuteQuery

Frends Task for executing queries in IBMDB2 database.

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](https://opensource.org/licenses/MIT)
[![Build](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml/badge.svg)](https://github.com/FrendsPlatform/Frends.IBMDB2/actions/workflows/ExecuteQuery.yml)
![Coverage](https://app-github-custom-badges.azurewebsites.net/Badge?key=FrendsPlatform/Frends.IBMDB2/Frends.IBMDB2.ExecuteQuery|main)

## Installing

You can install the Task via frends UI Task View.

### Native libraries (IBM Db2 clidriver)

The Task package contains the IBM Db2 clidriver (v11.5.9, from the official IBM download site) for both platforms, together with the matching managed `IBM.Data.Db2` drivers. The sources are kept in the `binaries` folder and packed under `runtimes/<rid>/native` and `runtimes/<rid>/lib/net8.0`.

- **Windows agents:** nothing to install. The Task adds `runtimes\win-x64\native` to `PATH` at runtime. The Microsoft Visual C++ 2013 runtime DLLs are bundled.
- **Linux agents:** the native libraries must be installed once per agent, because the agent doesn't search `runtimes/` for native libraries. Copy `binaries/linux_install_db2_deps.sh` and the `binaries/linux-x64` folder to the agent host (keep them side by side) and run as root:

  ```bash
  sudo bash linux_install_db2_deps.sh
  ```

  The script copies the libraries to `/opt/frends-db2-clidriver`, links `/var/buildTransitive/clidriver/lib` to it (a location the IBM driver looks for when the agent runs from `/var/lib/...`), sets `LD_LIBRARY_PATH` for `frends-agent` in a systemd drop-in (`/etc/systemd/system/frends-agent.service.d/frends-db2.conf`) and restarts the agent. The restart is needed because `LD_LIBRARY_PATH` is read only when the process starts.

  The script also installs the system package `libxml2` (required by the driver) if it's missing. If the agent's data directory isn't under `/var/lib`, the link has to point to `<path before the first "/lib">/buildTransitive/clidriver/lib` instead. Only one `LD_LIBRARY_PATH` setting is applied to the service, so if other tasks (e.g. SAP) set it in another drop-in, combine the paths in one `Environment` line.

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

### Create a NuGet package

`dotnet pack --configuration Release`

### Third-party licenses

StyleCop.Analyzer version (unmodified version 1.1.118) used to analyze code uses Apache-2.0 license, full text and source code can be found in [StyleCopAnalyzers GitHub](https://github.com/DotNetAnalyzers/StyleCopAnalyzers/blob/master/README.md)
