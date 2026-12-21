# Changelog

## [2.0.15] - 2026-12-18
- Fixed `DllNotFoundException` for the Db2 native libraries on Linux agents. The package built on Linux now ships both managed `IBM.Data.Db2` drivers and the Windows IBM Db2 clidriver (extracted at runtime next to the Task, with fallbacks); the correct driver is loaded based on the OS. The Linux clidriver is kept in the repository `binaries` folder and installed on agents with the script.
- Added `linux_install_db2_deps.sh` for installing the native libraries on Linux agents (see README).

## [2.0.0] - 2026-10-25
- **[Breaking Change]** Replaced `Result.ErrorMessage` with `Result.Error` object containing `Message` and `AdditionalInfo`.
- **[Breaking Change]** Error messages are no longer prefixed with transaction rollback details; use `Options.ErrorMessageOnFailure` to override the message.
- Added `ErrorMessageOnFailure` option for customizing the error message.
- Task now targets .NET 8.
- Added missing example values to the `QueryParameter` documentation.

## [1.1.0] - 2025-02-17
### Changed
- Update package Microsoft.CodeAnalysis.CSharp from 4.7.0 to 4.13.0
- Update package Newtonsoft.Json from 12.0.3 to 13.0.3

## [1.0.0] - 2023-10-24
### Added
- Initial implementation
