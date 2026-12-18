#!/bin/bash

# Installs the IBM Db2 clidriver libraries needed by Frends.IBMDB2.ExecuteQuery on a Linux Frends Agent.
# Run as root. The agent is restarted at the end.

if [ "$EUID" -ne 0 ]; then
  echo "Please run as root or use sudo"
  exit 1
fi

currentPath=$(dirname "$(readlink -f "$0")")
sourcePath="$currentPath/linux-x64"
libsPath="/opt/frends-db2-clidriver"

if [[ ! -d "$sourcePath" ]]; then
  echo "Source folder $sourcePath not found"
  exit 1
fi

echo "Copying Db2 libraries from $sourcePath to $libsPath"
mkdir -p "$libsPath"
cp -r "$sourcePath"/. "$libsPath"/

# The IBM managed driver looks for the clidriver in <path before first "/lib">/buildTransitive/clidriver/lib.
# For the agent data directory /var/lib/frends-system-data/... this resolves to /var/buildTransitive/clidriver/lib.
fallbackDir="/var/buildTransitive/clidriver"
mkdir -p "$fallbackDir"
ln -sfn "$libsPath" "$fallbackDir/lib"
echo "Linked $fallbackDir/lib -> $libsPath"

# Add the library path to the agent's environment
overrideDir="/etc/systemd/system/frends-agent.service.d"
mkdir -p "$overrideDir"
printf '[Service]\nEnvironment="LD_LIBRARY_PATH=%s"\n' "$libsPath" > "$overrideDir/frends-db2.conf"

echo "Reloading systemd..."
systemctl daemon-reload

echo "Restarting Frends Agent..."
systemctl restart frends-agent
echo "Success. Installation of Db2 libraries completed."
