# Com.H.GraphAPI

## Releasing

1. Bump `<Version>` in `src/Com.H.GraphAPI.csproj` and replace `<PackageReleaseNotes>` with this
   version's changes only, keeping the closing link to the earlier versions' notes. The major
   version follows the .NET generation: it became 11 when the net11.0 build was added. NuGet
   drops a fourth part that is zero, so `11.0.0.0` is published as `11.0.0`.
2. Keep `nuget.md` in step with `README.md`. `nuget.md` is the short form that ships inside the
   package: the same opening, quick start and API summary, with the longer sections left to the
   GitHub page it links to.
3. Update the direct package references to the latest stable versions, then audit with
   `dotnet restore -p:NuGetAuditMode=all -p:NuGetAuditLevel=low`. Three references are the way
   they are on purpose, each with a comment where it is referenced:
   - `Microsoft.SourceLink.GitHub` stays on the 10.0.x line. 11.0.100 makes the net8.0 and
     net9.0 builds warn.
   - `System.Text.Json` (netstandard2.0 only) is kept at the same version as `Com.H` and
     `Com.H.Data.Common`.
   - `Microsoft.Identity.Client` is a range capped below its next major version.
4. Run both test projects (below).
5. Leave the changes uncommitted until the owner has reviewed the diff. Commit messages carry no
   AI attribution.
6. Commit and push, then pack (below). The owner uploads the package to nuget.org.

## Source stepping: keep `EmbedAllSources`

`src/Com.H.GraphAPI.csproj` sets `<EmbedAllSources>true</EmbedAllSources>` (first shipped in
11.0.0), so the source of every file is inside the package's PDB. Do not remove it.

Without it, Source Link alone does not guarantee that a downstream developer can step into this
library's source. If the drive-letter casing used to invoke the build differs from what git
reports for the repo root (`c:\` vs `C:\`), the compiler silently skips the source-path rewrite
that Source Link depends on, and stepping then fails for some target frameworks. There is no
warning or error.

`SOURCELINK-STEPPING.md` in the `Com.H` repository (github.com/H7O/Com.H) has the full
explanation, a reproduction, and a small program (slcheck) that checks a built assembly and says
whether each target framework will step. `Com.H`, `Com.H.Data.Common` and `Com.H.Net.Ssh` carry
the same fix.

## Packing

Every Release build sets `ContinuousIntegrationBuild`, and a pack of any other configuration
stops with an error before it builds, so Visual Studio's right-click Pack and this command
produce the same package:

```powershell
dotnet pack .\src\Com.H.GraphAPI.csproj -c Release
```

Commit and push before packing, so the commit the PDB points at exists on GitHub. Then check the
package: run slcheck on `src\bin\Release` (every row should read `embedded` equal to `docs`, and
`OK`), and check that the `commit` in the `.nuspec`'s `<repository>` element equals
`git rev-parse HEAD`.

## Tests

```powershell
dotnet test tests            # .NET 10 and .NET 11, one run each
dotnet test tests.net481     # .NET Framework 4.8.1, against the netstandard2.0 build
```

At 11.0.0: 68 tests on each of .NET 10 and .NET 11, and 68 on `tests.net481`.

`tests.net481` compiles the files of `tests\` by name, so a new test file must also be added to
the `<Compile Include>` list in `tests.net481/Tests.Net481.csproj`.

The tests never reach the network: `tests/CapturingHandler.cs` stands in for Graph, and every
test passes a ready-made token. So nothing here runs `GIExtensions` or MSAL. After raising the
`Microsoft.Identity.Client` floor, check that path by hand: request a token with placeholder IDs
and confirm the failure is an `MsalServiceException` from Entra ID, not an assembly-load error.
Do it on .NET Framework too, where MSAL and this library must agree on one `System.Text.Json`.

## Docs

`README.md` and `nuget.md` are written for someone meeting the library for the first time. Before
a release, compile every code snippet they show against the packed package, on .NET Framework as
well as the newest .NET. A claim about which frameworks are supported comes from the `lib/`
folders of the dependencies' packages, not from the .NET Standard compatibility table.
