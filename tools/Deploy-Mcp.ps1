# Publishes the Kakiwari MCP server (kakiwari-mcp) to a fixed place, so an MCP client can be pointed at it
# once and keep using it across rebuilds of the repository.
#
# Usage: pwsh tools/Deploy-Mcp.ps1 [-Destination <dir>]
#   default destination: %LOCALAPPDATA%\Kakiwari\mcp
# Register it once with Claude Code (user scope):
#   claude mcp add --scope user kakiwari -- "<destination>\kakiwari-mcp.exe" --open-in-code "<VS Code>\bin\code.cmd"
#
# The server may be running (a client keeps it open): a file in use cannot be overwritten on Windows,
# but it can be renamed. So each file is published to a staging folder first, and a file that cannot be
# overwritten is renamed out of the way (*.old-<time>) before the new one is copied in. Running servers
# keep their old files; the next start runs the new build (reconnect it: /mcp in Claude Code). Old files
# are deleted on a later deploy once nothing holds them.

param([string]$Destination = (Join-Path $env:LOCALAPPDATA 'Kakiwari\mcp'))

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\Kakiwari.Mcp\Kakiwari.Mcp.csproj' | Resolve-Path
$rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$staging = Join-Path ([System.IO.Path]::GetTempPath()) "kakiwari-mcp-staging-$PID"

try {
    dotnet publish $project -c Release -r $rid --no-self-contained -o $staging --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

    New-Item -ItemType Directory $Destination -Force | Out-Null
    Get-ChildItem $Destination -Recurse -File -Filter '*.old-*' | ForEach-Object {
        try { Remove-Item $_.FullName -Force } catch { } # still held by a running server: next time
    }

    $stamp = Get-Date -Format 'yyyyMMddHHmmss'
    $moved = 0
    foreach ($file in Get-ChildItem $staging -Recurse -File) {
        $relative = [System.IO.Path]::GetRelativePath($staging, $file.FullName)
        $target = Join-Path $Destination $relative
        New-Item -ItemType Directory (Split-Path $target) -Force | Out-Null
        try {
            Copy-Item $file.FullName $target -Force
        }
        catch [System.IO.IOException] {
            Rename-Item $target "$(Split-Path $target -Leaf).old-$stamp"
            Copy-Item $file.FullName $target -Force
            $moved++
        }
    }

    $exe = Join-Path $Destination 'kakiwari-mcp.exe'
    Write-Host "Deployed: $exe"
    if ($moved -gt 0) { Write-Host "$moved file(s) were in use and were renamed aside: reconnect the server (/mcp in Claude Code) to run the new build." }
    # With VS Code's command, the server opens each deck it creates there.
    $code = (Get-Command code.cmd, code -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    $open = if ($code) { " --open-in-code `"$code`"" } else { '' }
    Write-Host "Register once:  claude mcp add --scope user kakiwari -- `"$exe`"$open"
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}
