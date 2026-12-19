# SYX Studio
Windows sample and patch workspace starter.

## Build
Open `SYXStudio.csproj` in Visual Studio 2022 with the .NET desktop development workload, or run `dotnet restore` then `dotnet run` with .NET 8 SDK installed.

## Current build
- Import and preview WAV/MP3 files
- Sample library list
- MIDI input device selection and note detection

SysEx patch formats are synthesizer-specific; this starter intentionally does not generate invalid universal .syx files.