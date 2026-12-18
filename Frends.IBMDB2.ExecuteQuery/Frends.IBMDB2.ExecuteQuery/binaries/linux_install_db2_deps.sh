#!/bin/bash

# Installs the IBM Db2 clidriver libraries needed by Frends.IBMDB2.ExecuteQuery on a Linux Frends Agent.
# Run as root. The agent is restarted at the end.

if [ "$EUID" -ne 0 ]; then
  echo "Please run as root or use sudo"
  exit 1
fi

currentPath=$(dirname "$(readlink -f "$0")")
sourcePath="$currentPath/linux-x64/clidriver"
libsPath="/opt/frends-db2-clidriver"

# libdb2.so depends on the system libxml2 (libxml2.so.2)
if ! ldconfig -p | grep -q "libxml2.so.2"; then
  echo "libxml2 not found, installing..."
  if command -v apt-get >/dev/null 2>&1; then
    apt-get update -qq && apt-get install -y -qq libxml2
  elif command -v dnf >/dev/null 2>&1; then
    dnf install -y libxml2
  elif command -v yum >/dev/null 2>&1; then
    yum install -y libxml2
  elif command -v zypper >/dev/null 2>&1; then
    zypper --non-interactive install libxml2
  else
    echo "Could not detect a package manager. Please install libxml2 manually."
    exit 1
  fi
  if ! ldconfig -p | grep -q "libxml2.so.2"; then
    echo "libxml2 installation failed. Please install libxml2 manually."
    exit 1
  fi
fi

if [[ ! -d "$sourcePath" ]]; then
  echo "Source folder $sourcePath not found"
  exit 1
fi

echo "Copying Db2 libraries from $sourcePath to $libsPath"
rm -rf "$libsPath"
mkdir -p "$libsPath"
cp -r "$sourcePath"/. "$libsPath"/

# The IBM managed driver looks for the clidriver in <path before first "/lib">/buildTransitive/clidriver/lib.
# For the agent data directory /var/lib/frends-system-data/... this resolves to /var/buildTransitive/clidriver/lib.
fallbackDir="/var/buildTransitive/clidriver"
mkdir -p "$(dirname "$fallbackDir")"
rm -rf "$fallbackDir"
ln -sfn "$libsPath" "$fallbackDir"
echo "Linked $fallbackDir -> $libsPath"

# Add the library path to the agent's environment
overrideDir="/etc/systemd/system/frends-agent.service.d"
mkdir -p "$overrideDir"
printf '[Service]\nEnvironment="LD_LIBRARY_PATH=%s/lib"\n' "$libsPath" > "$overrideDir/frends-db2.conf"

echo "Reloading systemd..."
systemctl daemon-reload

echo "Restarting Frends Agent..."
systemctl restart frends-agent
echo "Success. Installation of Db2 libraries completed."
