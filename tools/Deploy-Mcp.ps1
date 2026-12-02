# Publishes the Kakiwari MCP server (kakiwari-mcp) to a fixed place, so an MCP client can be pointed at it
# once and keep using it across rebuilds of the repository.
#
# Usage: pwsh tools/Deploy-Mcp.ps1 [-Destination <dir>]
#   default destination: %LOCALAPPDATA%\Kakiwari\mcp
# Register it once with Claude Code (user scope):
#   claude mcp add --scope user kakiwari -- "<destination>\kakiwari-mcp.exe"
# After a redeploy, reconnect the server in the client (/mcp in Claude Code). If the copy fails because
# the file is in use, disconnect it there first.

param([string]$Destination = (Join-Path $env:LOCALAPPDATA 'Kakiwari\mcp'))

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\Kakiwari.Mcp\Kakiwari.Mcp.csproj' | Resolve-Path
$rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
dotnet publish $project -c Release -r $rid --no-self-contained -o $Destination --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed (if a file is in use, disconnect the server in the MCP client and run again)' }

$exe = Join-Path $Destination 'kakiwari-mcp.exe'
Write-Host "Deployed: $exe"
Write-Host "Register once:  claude mcp add --scope user kakiwari -- `"$exe`""
