# Builds the Kakiwari VS Code extension with the language server and the MCP server inside it, and installs it into this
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
    # The language server and the MCP server ship together in server/ (they share every file they both have):
    # framework-dependent here (.NET 10 must be installed), for this machine only. A release builds them
    # self-contained, per platform (.github/workflows/release.yml). The command "Add the MCP Server to
    # Claude Code" copies server/ out to a place of its own.
    if (Test-Path server) { Remove-Item server -Recurse -Force }
    if (Test-Path mcp) { Remove-Item mcp -Recurse -Force }
    $rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    dotnet publish ..\..\Kakiwari.Lsp\Kakiwari.Lsp.csproj -c Release -r $rid --no-self-contained -o server --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    dotnet publish ..\..\Kakiwari.Mcp\Kakiwari.Mcp.csproj -c Release -r $rid --no-self-contained -o server --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed (mcp)' }

    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'npm run build failed' }

    # The license, the notices and the changelog go into the package with it, from the repository's root.
    foreach ($file in 'LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES.md', 'CHANGELOG.md') { Copy-Item (Join-Path $extension "..\..\$file") $extension }

    $vsix = Join-Path $extension 'kakiwari.vsix'
    npx --yes @vscode/vsce package -o $vsix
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
