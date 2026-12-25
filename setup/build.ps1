# Builds FileTint-Setup.exe, which carries the Explorer helper DLL, the settings app, the licence files and the words
# of each language (strings\*.json) inside it.
# Build those first (settings\build.ps1, explorer\build.cmd). The default paths are the public repository layout.
param(
 [string]$Dll=(Join-Path (Split-Path $PSScriptRoot) 'explorer\FileTint.dll'),
 [string]$Settings=(Join-Path (Split-Path $PSScriptRoot) 'settings\FileTint.Settings.exe'),
 [string]$License=(Join-Path (Split-Path $PSScriptRoot) 'LICENSE'),
 [string]$Notices=(Join-Path (Split-Path $PSScriptRoot) 'THIRD-PARTY-NOTICES.md'),
 [string]$DotnetNotices=(Join-Path (Split-Path $PSScriptRoot) 'settings\DOTNET-THIRD-PARTY-NOTICES.txt'),
 [string]$Icon=(Join-Path (Split-Path $PSScriptRoot) 'settings\FileTint.ico'),
 [string]$Strings=(Join-Path (Split-Path $PSScriptRoot) 'strings'),
 [string]$Out=(Join-Path $PSScriptRoot 'FileTint-Setup.exe'))
$ErrorActionPreference='Stop'
foreach($f in $Dll,$Settings,$License,$Notices,$DotnetNotices,$Icon,$Strings){if(!(Test-Path $f)){throw "Missing $f"}}
& (Join-Path $Strings 'check.ps1') -Strings $Strings
$v=(Get-Item $Settings).VersionInfo;$v="$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)"
if(-not (Select-String -Path (Join-Path $PSScriptRoot 'Setup.cs') -SimpleMatch "string Version=`"$v`";" -Quiet)){throw "The settings app says version $v (its .csproj), Setup.cs another"}
$words=@(Get-ChildItem (Join-Path $Strings '*.json') | ForEach-Object {"/resource:$($_.FullName),Strings.$($_.Name)"})
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
Push-Location $PSScriptRoot
try{
 & "$fx\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$Out" /win32manifest:setup.manifest "/win32icon:$Icon" `
  "/resource:$Dll,FileTint.dll" "/resource:$Settings,FileTint.Settings.exe" "/resource:$License,LICENSE.txt" "/resource:$Notices,THIRD-PARTY-NOTICES.md" `
  "/resource:$DotnetNotices,DOTNET-THIRD-PARTY-NOTICES.txt" @words `
  "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\WindowsBase.dll" /r:System.Xaml.dll /r:System.Web.Extensions.dll Setup.cs
 if($LASTEXITCODE){throw 'Setup build failed'}
}finally{Pop-Location}
