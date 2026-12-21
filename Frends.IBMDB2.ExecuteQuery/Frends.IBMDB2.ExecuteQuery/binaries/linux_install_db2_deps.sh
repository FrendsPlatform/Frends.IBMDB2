#!/bin/bash

# Installs the system libraries needed by the IBM Db2 clidriver of Frends.IBMDB2.ExecuteQuery on a Linux Frends Agent:
# libxml2 (libxml2.so.2) and PAM (libpam.so.0). Most distributions already have them.
# The clidriver itself is shipped in the Task package and extracted by the Task at runtime.
# Run as root. No Agent restart is needed.

if [ "$EUID" -ne 0 ]; then
  echo "Please run as root or use sudo"
  exit 1
fi

install_package() {
  if command -v apt-get >/dev/null 2>&1; then
    apt-get update -qq && apt-get install -y -qq "$1"
  elif command -v dnf >/dev/null 2>&1; then
    dnf install -y "$2"
  elif command -v yum >/dev/null 2>&1; then
    yum install -y "$2"
  elif command -v zypper >/dev/null 2>&1; then
    zypper --non-interactive install "$2"
  else
    echo "Could not detect a package manager. Please install $2 manually."
    exit 1
  fi
}

ensure_library() {
  if ldconfig -p | grep -q "$1"; then
    echo "$1 found"
    return
  fi
  echo "$1 not found, installing..."
  install_package "$2" "$3"
  if ! ldconfig -p | grep -q "$1"; then
    echo "$1 is still missing. Please install it manually."
    exit 1
  fi
}

ensure_library "libxml2.so.2" "libxml2" "libxml2"
ensure_library "libpam.so.0" "libpam0g" "pam"

echo "Success. The system libraries required by the IBM Db2 clidriver are installed."