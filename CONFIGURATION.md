# Development configuration

Ember Media Manager 1.19.3 is maintained on the `fernando-development` branch of the SirRedwind fork. The application targets Windows x86 and x64 using .NET Framework 4.8. Both architectures share one source tree and branch. Use x64 for primary side-by-side acceptance and verify shared changes on both x64 and x86.

## Development environment

- Install Visual Studio with the .NET desktop development workload, MSBuild, the .NET Framework 4.8 developer pack and NuGet tooling.
- Clone the [SirRedwind fork](https://github.com/SirRedwind/Ember-MM-Newscraper) and check out `fernando-development`. Configure DanCooper's repository as the fetch-only `upstream` remote.
- Keep workstation paths, NAS hosts and shares, production locations, private backup locations and test environment details in your local `CONFIGURATION.local.md`. Git excludes that file. Keep credentials in their existing protected settings or credential store.

Example Git setup for a new checkout:

```powershell
git clone --branch fernando-development https://github.com/SirRedwind/Ember-MM-Newscraper.git
Set-Location Ember-MM-Newscraper
git remote add upstream https://github.com/DanCooper/Ember-MM-Newscraper.git
git remote set-url --push upstream DISABLED
git remote -v
```

The upstream push URL `DISABLED` prevents accidental publication to upstream.

## Build and verify

Open `Ember Media Manager.sln` in Visual Studio and restore the solution's NuGet packages. Select **Release | x86**. From a Visual Studio Developer PowerShell, the equivalent build command is:

```powershell
MSBuild.exe 'Ember Media Manager.sln' /m:1 /nr:false /p:UseSharedCompilation=false /t:Build /p:Configuration=Release /p:Platform=x86
```

The standard deployable output is `EmberMM - Release - x86`. After an application build, verify the complete release layout and SHA-256 manifest, including the exact binaries exercised in tests. Keep build output, manifests and portable recovery copies out of source control.

For the Windows x64 build, use the **64-bit** MSBuild executable in `MSBuild\Current\Bin\amd64\MSBuild.exe` and set `/p:Platform=x64`. Its output is `EmberMM - Release - x64`. Keep the manifests and recovery copies separate by architecture. Roll back using a verified checkpoint for the deployed architecture. The x64 build uses the version-matched MediaInfo CLI, curl DLL and legacy MediaInfo DLL in `EmberAPI/x64`, as well as the x64 FFmpeg and SQLite interop libraries. The CLI and DLL notices are included in the output.

## Isolated testing

- Use a separate working directory containing a disposable Ember profile, database copy and test media. Keep the production application, database, profiles, settings, caches and media outside the test environment.
- Put temporary fixtures, copied databases, test logs and local manifests in an ignored workspace directory such as `.tmp`. Document any environment-specific locations in `CONFIGURATION.local.md`.
- Use a consistent database backup when reproducing production behavior. Redirect source and file paths to disposable media before exercising any operation that writes metadata, NFOs or files.
- Run all fixtures with `pwsh EmberAPI_Test/run-fixtures.ps1` (PowerShell 7 and the C# compiler of Visual Studio). It tests the x64 and x86 builds in copies in the Temp folder, with an invented library and video, and its exit code is the number of failed runs. Pass `-BuildX64`, `-BuildX86` and `-Work` for other folders, `-Names` for some of the fixtures and `-Details` for their results. A fixture that needs modules, a library, parameters or a quiet computer gets a line in the table of the script. Record fixture evidence, isolated live retrieval and production observations separately.
- Fixtures have to work on x64 and x86. A fixture that contains `"--x64"` gets this parameter on x64. Verify module loading, SQLite, MediaInfo, FFmpeg, settings, and persistence before a manual side-by-side application test.

## Production deployment and recovery

The established deployment workflow is manual. Close Ember, ensure the current release can be recovered, and synchronize the verified application files from the matching `EmberMM - Release - x64` or `EmberMM - Release - x86` directory to the intended installation. Remove obsolete application files using the previous and current release manifests as the scope. Preserve profiles, databases, settings, logs, caches and media. After deployment, verify every release file against the SHA-256 manifest before production testing.

After acceptance, record scope and evidence in the [development changelog](docs/FERNANDO-DEVELOPMENT-CHANGELOG.md) and update the [roadmap](docs/DEVELOPMENT-ROADMAP.md). Review the full diff, run `git diff --check` and preserve a verified portable copy of the accepted architecture without profile data. Create an annotated recovery tag using `fernando-<application-version>-<architecture>-<scope>`. Push the accepted development commit and checkpoint tag to `origin` only, following [AGENTS.md](AGENTS.md).

## Private configuration template

Create `CONFIGURATION.local.md` at the repository root and record the actual values using these fields:

- Development workspace, Visual Studio MSBuild and fixture tool paths.
- Production application, profiles, current database and log locations.
- Configured local and NAS source roots and the date their availability was verified.
- Isolated test runtime, database and disposable media locations.
- Existing verified release manifests, checkpoint folders, database backups and recovery records.

Verify the exclusion before adding public documentation to Git:

```powershell
git check-ignore CONFIGURATION.local.md
git ls-files -- CONFIGURATION.local.md
```

The first command should identify the ignored file. The second should produce no output.
