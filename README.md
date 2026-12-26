# Bigger Launcher

A small Windows launcher that updates Lua scripts and MQ2Nav meshes for MacroQuest from
[`PrestigeCodeWorldwide/lua_scripts`](https://github.com/PrestigeCodeWorldwide/lua_scripts),
and self-updates from this repository's [Releases](https://github.com/PrestigeCodeWorldwide/bigger_launcher/releases).

## Repository layout

- `src/` — C#/.NET 10 WinForms source code for the launcher. **This is where to make PRs.**
- `repo.zip` — password-protected archive of `lua_scripts`, automatically committed to `main` by that repo's
  `.github/workflows/release.yml`. Ignore this file when working on the launcher.
- GitHub Releases — published `BiggerLauncher.exe` assets. The launcher checks `/releases/latest` for updates.

## Contributing

1. Fork this repo (or create a branch), edit files under `src/`, and open a pull request into `main`.
2. Do not commit `bin/`, `obj/`, or compiled `.exe` files — releases are published from the built single-file exe.
3. Bump `<Version>` in `src/BiggerLauncher.csproj` when publishing a change so self-update picks it up.

## Building

Requires the .NET 10 SDK (Windows):

```powershell
dotnet publish src/BiggerLauncher.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o <output-dir>
```

Place `BiggerLauncher.exe` in the MacroQuest root (next to `lua\` and `resources\MQ2Nav\`). It updates in place:

- `.navmesh` files anywhere in `lua_scripts` (currently `navmeshes/`) go flat into `.\resources\MQ2Nav`.
- All other files go into `.\lua` preserving their relative paths.
- Files with a matching git blob SHA-1 are skipped; local-only files are never deleted.
