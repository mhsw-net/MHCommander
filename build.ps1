# Builds MHCommander into a single dist\MHCommander.exe
# Requires .NET SDK (any recent one); the output targets .NET Framework 4.8,
# which is part of Windows 10 1903 and every Windows 11 - nothing to install.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

dotnet publish "$root\src\MHCommander.csproj" -c Release -o "$root\dist" --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# publish drops an app.config next to the exe; it only names the CLR version the
# exe already defaults to, so the release stays a single file
Remove-Item "$root\dist\MHCommander.exe.config" -ErrorAction SilentlyContinue

$exe = Join-Path $root 'dist\MHCommander.exe'
$kb = [math]::Round((Get-Item $exe).Length / 1KB)
"Done: $exe ($kb kB)"
