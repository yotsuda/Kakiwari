# Builds the Kakiwari VS Code extension with the language server inside it, and installs it into this
# machine's VS Code.
#
# Run it after changing the compiler (Kakiwari.Core / Kakiwari.Lsp) or the extension (editors/vscode),
# then run "Developer: Reload Window" in the open VS Code windows. Open windows run the server from a
# copy in %TEMP%, so the reinstall can overwrite the installed one while they are open.
#
# Usage: pwsh tools/Package-And-Install.ps1 [-NoInstall]
#   -NoInstall  build editors/vscode/kakiwari.vsix only, don't install it

param([switch]$NoInstall)

$ErrorActionPreference = 'Stop'
$extension = Join-Path $PSScriptRoot '..\editors\vscode' | Resolve-Path
Push-Location $extension
try {
    # The server ships in server/, framework-dependent (.NET 10 must be installed), for this machine only.
    if (Test-Path server) { Remove-Item server -Recurse -Force }
    $rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    dotnet publish ..\..\Kakiwari.Lsp\Kakiwari.Lsp.csproj -c Release -r $rid --no-self-contained -o server --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    # The presentation viewer (Windows only), started by "Kakiwari: Present".
    if ($IsWindows) {
        dotnet publish ..\..\Kakiwari.Show\Kakiwari.Show.csproj -c Release -r $rid --no-self-contained -o server\show --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish (Kakiwari.Show) failed' }
        # One copy of the faces: the viewer is started with KAKIWARI_FONTS pointing at server\fonts.
        Remove-Item server\show\fonts -Recurse -Force
    }

    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'npm run build failed' }

    $vsix = Join-Path $extension 'kakiwari.vsix'
    npx --yes @vscode/vsce package --allow-missing-repository --skip-license -o $vsix
    if ($LASTEXITCODE -ne 0) { throw 'vsce package failed' }

    if (-not $NoInstall) {
        code --install-extension $vsix --force
        if ($LASTEXITCODE -ne 0) { throw 'code --install-extension failed' }
        Write-Host 'Installed. Run "Developer: Reload Window" in the open VS Code windows.'
    }
}
finally {
    Pop-Location
}
