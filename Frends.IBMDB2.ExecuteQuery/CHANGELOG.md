# Changelog

## [2.0.17] - 2026-12-21
- Fixed `DllNotFoundException` for the IBM Db2 native libraries on Linux and Windows agents. The Task package now ships the managed `IBM.Data.Db2` drivers and the IBM Db2 clidriver for both platforms; at runtime the Task extracts the clidriver for the current OS next to itself and loads it from there.
- Added `linux_install_db2_deps.sh` for installing the system libraries required by the driver (`libxml2`, `libpam`) on Linux agents.
- The Task loads its own `IBM.Data.Db2` driver into the Process load context, so a driver for another OS provided by the Agent or other Tasks is not used.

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
