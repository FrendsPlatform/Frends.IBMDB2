# Changelog

## [2.0.19] - 2026-12-21
- Fixed `DllNotFoundException` for the IBM Db2 native libraries on Linux and Windows agents. The Task package now ships the managed `IBM.Data.Db2` drivers and the IBM Db2 clidriver for both platforms.
- The Task loads its own `IBM.Data.Db2` driver into the Process load context, so a driver for another OS provided by the Agent or other Tasks is not used.
- On Windows, if another IBM Db2 clidriver version is already loaded in the Agent process, the Task reuses it together with the `IBM.Data.Db2.dll` located next to it.
- NOTE: On Linux the driver requires the system preinstalled libraries `libxml2` and `libpam` (most distributions include them).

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
