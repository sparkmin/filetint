# Builds FileTint.Settings.exe: one self-contained file (about 60 MB) that runs without a .NET install.
# Needs the .NET 10 SDK. NuGet.config here lists no package source, so the build uses only what the SDK and the local
# package cache already hold and never goes to the network. The notices of the .NET runtime in it come out beside it as
# DOTNET-THIRD-PARTY-NOTICES.txt.
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try{
 & (Join-Path (Split-Path $PSScriptRoot) 'strings\check.ps1')
 dotnet publish FileTint.Settings.csproj -c Release -o publish --nologo
 if($LASTEXITCODE){throw 'Settings build failed'}
 Copy-Item publish\FileTint.Settings.exe,publish\DOTNET-THIRD-PARTY-NOTICES.txt . -Force
}finally{Pop-Location}
