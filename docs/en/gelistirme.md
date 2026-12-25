# For developers

[← Home](../../README.en.md) · [Türkçe](../tr/gelistirme.md)

Notum is built with .NET 9, WPF and a local SQLite database (WAL + FTS5). Architecture decisions, security details and known pitfalls are in [yol-haritam.md](../../yol-haritam.md) (Turkish).

## Building

You need Windows and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). Run these in the root folder:

```powershell
dotnet build
dotnet run
dotnet test
```

## Project structure

| Location | Contents |
| --- | --- |
| `src/Notum.App/` | The app: views, view models, data layer, services |
| `tests/Notum.Tests/` | xUnit unit, security and WPF interface tests |
| `kurulum/` | Inno Setup script, version and installer scripts |
| `.github/workflows/` | `ci.yml` builds and tests, `release.yml` publishes |
| `Directory.Build.props` | The only source of the version number |
| `Directory.Packages.props` | NuGet package versions |
| `docs/` | Documentation by language; for translating, see [CEVIRI.md](../CEVIRI.md) (Turkish) |

## Data and encryption

- Data is in `%LocalAppData%\Notum`. Note text is Markdown; color, size, highlight and alignment are written with `<span>`.
- Locked notes are encrypted with AES-256-GCM; the key is derived from the password with PBKDF2-SHA256 (600,000 iterations) and HKDF. Attachments are separate `.notumek` files.
- Encrypted full backups (`.notumbak`) use the same methods.
- The database is copied before a schema migration and before an in-app update.

## Installer

```powershell
powershell -ExecutionPolicy Bypass -File kurulum\kurulum-olustur.ps1
```

This needs the .NET 9 SDK and Inno Setup 6; the file is written to the `dagitim` folder.

- **Standart kurulum** (Standard) installs to `C:\Program Files\Notum`, **Yalnızca benim için** (Only for me) to `%LocalAppData%\Programs\Notum`. Updates keep the same type.
- Silent installation: `/VERYSILENT` together with `/ALLUSERS` or `/CURRENTUSER`.

## Publishing a new version

1. `powershell -ExecutionPolicy Bypass -File kurulum\surum-degistir.ps1 X.Y.Z`
2. Write the changes in `SURUMLER.md`, then commit and push.
3. When the GitHub tests pass, push the tag: `git tag vX.Y.Z`, then `git push origin vX.Y.Z`.

`release.yml` runs the tests, builds the installer and publishes it on the [Releases](https://github.com/sirrakadembasti/notlar/releases) page. Publishing stops if the tag does not match the app version. The in-app update uses that page and the file's SHA-256 hash.
