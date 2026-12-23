# Writes menu-strings.h for command.cpp (build.cmd runs this first): File Explorer's menu's languages, one for each
# strings\<language>.json, and the menu's words in each, the keys from Menu. on in en.json's order. A text a language
# lacks is English's; a ".one" form (said of 1) it lacks is its own text for other numbers. File Explorer reads no file
# for this: the words are in the DLL.
param([string]$Strings=(Join-Path $PSScriptRoot '..\..\strings'))
$ErrorActionPreference='Stop'
& (Join-Path $Strings 'check.ps1') -Strings $Strings
function Read-Words([string]$path){
    $words=New-Object 'System.Collections.Generic.Dictionary[string,string]' # keys compared case and all, as check.ps1 does
    foreach($p in ([IO.File]::ReadAllText($path,[Text.Encoding]::UTF8) | ConvertFrom-Json).PSObject.Properties){$words[$p.Name]=$p.Value}
    return $words
}
function Quote([string]$text){return 'L"'+($text -replace '\\','\\' -replace '"','\"' -replace "`r",'\r' -replace "`n",'\n')+'"'}
$english=Read-Words (Join-Path $Strings 'en.json')
$keys=@(([IO.File]::ReadAllText((Join-Path $Strings 'en.json'),[Text.Encoding]::UTF8) | ConvertFrom-Json).PSObject.Properties.Name | Where-Object {$_.StartsWith('Menu.')})
# English first: the menu's language when File Explorer's has no file
$codes=@('en')+@(Get-ChildItem (Join-Path $Strings '*.json') | ForEach-Object BaseName | Where-Object {$_ -ne 'en'} | Sort-Object)
$names=foreach($key in $keys){
    $name=$key.Substring(5) -replace '\.','_'
    if($name -notmatch '^[A-Za-z][A-Za-z0-9_]*$'){throw "strings: $key cannot name a C++ constant"}
    $name
}
$twice=@($names | Group-Object -CaseSensitive | Where-Object Count -gt 1 | ForEach-Object Name)
if($twice.Count){throw "strings: keys from Menu. on that name the same C++ constant: $($twice -join ', ')"}
$rows=foreach($code in $codes){
    $words=Read-Words (Join-Path $Strings "$code.json")
    $texts=foreach($key in $keys){
        $base=if($key.EndsWith('.one')){$key.Substring(0,$key.Length-4)}else{$key}
        if($words.ContainsKey($key)){$words[$key]}elseif($key -ne $base -and $words.ContainsKey($base)){$words[$base]}else{$english[$key]}
    }
    "    {"+(($texts | ForEach-Object {Quote $_}) -join ',')+"}, // $code"
}
$header=@(
    '// Made by strings.ps1 from strings\*.json at each build: change those, not this.'
    "enum class Phrase {$($names -join ',')};"
    "static const wchar_t* const menuLanguages[]={$(($codes | ForEach-Object {Quote $_}) -join ',')};"
    "static const wchar_t* const menuWords[][$($keys.Count)]={"
)+@($rows)+@('};','')
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'menu-strings.h'),($header -join "`n"),(New-Object Text.UTF8Encoding $false))
