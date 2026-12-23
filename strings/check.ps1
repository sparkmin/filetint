# Checks strings\<language>.json against en.json before a build uses them. One file holds a language's words for the
# settings app, File Explorer's menu (keys from Menu. on) and the installer (from Setup. on); a file alone adds the
# language to all three, and a text it lacks is shown in English. The three builds run this.
#  error, the build stops: a file that is not a standard JSON object of texts (the settings app reads JSON strictly); no
#    en.json; a file name that is not a language's code and .json (two or three small letters, such as fr.json: the
#    programs find Windows' language by that code, not by fr-CA or zh-Hans); no LanguageName or an empty one (the
#    settings app's language menu names the language so); a control character other than a line break; an empty text
#    where English's is not (some code reads its first letter); a {name} the code does not give that text (it would be
#    shown as it is); a text the settings app splits at | with another number of parts than English's; a
#    Setup.ShortcutName that is not a file name or is a device's (NUL, COM1: the installer makes and deletes that .lnk
#    in the Start menu with administrator rights); an XmlLanguage that is not a language tag
#  warning: a key that English has and the language lacks (English is shown), a key English does not have (not used), or
#    a {name} that English has and the language leaves out
# A ".one" key (the text said of 1) is one only some languages have. Names are compared case and all.
param([string]$Strings=$PSScriptRoot)
$ErrorActionPreference='Stop'
# texts the code gives a value in more than one form, for languages that say it differently: {rule} and {Rule}
# (starting a sentence), {line} and {lower} (with a small first letter), {colour} and {colourLower} (English) and
# {colourRo} (with the Korean particle)
$forms=@{SkipRule=,@('rule','Rule');FirstRule=,@('rule','Rule');RemoveNumbered=,@('line','lower')
    'Menu.PaintLast'=,@('colour','colourLower','colourRo');'Menu.PaintAllLast'=,@('colour','colourLower','colourRo')}
# the texts the settings app splits at | (T.A in Text.cs)
$parts='ItemPreviewNames','ColorNames','Kinds','Matches','DateModes','SizeModes','DayModes','PreviewNames','FirstNames','FirstTimes','AxisHct','AxisHsv'
# Windows' strict JSON reader, which PowerShell 7 lacks: there a file passes as ConvertFrom-Json takes it
$strict=try{[Windows.Data.Json.JsonValue,Windows.Data.Json,ContentType=WindowsRuntime]}catch{$null}
$errors=New-Object System.Collections.Generic.List[string]
function Get-Names([string]$text){
    $names=New-Object 'System.Collections.Generic.HashSet[string]'
    foreach($m in [regex]::Matches($text,'\{(\w+)\}')){[void]$names.Add($m.Groups[1].Value)}
    return ,$names
}
# the file's texts, or $null when it is not a JSON object of texts
function Read-Words([string]$path){
    $file=Split-Path $path -Leaf
    $text=[IO.File]::ReadAllText($path,[Text.Encoding]::UTF8)
    # ConvertFrom-Json also takes 'quotes' and bare names, which the settings app does not
    try{if($strict){$null=$strict::Parse($text)};$json=$text | ConvertFrom-Json}catch{$errors.Add("$file is not standard JSON: $($_.Exception.Message)");return $null}
    if($json -isnot [Management.Automation.PSCustomObject]){$errors.Add("$file is not a JSON object of texts");return $null}
    $words=New-Object 'System.Collections.Generic.Dictionary[string,string]'
    foreach($p in $json.PSObject.Properties){
        if($p.Value -isnot [string]){$errors.Add("$file`: $($p.Name) is not a text");continue}
        $words[$p.Name]=$p.Value
    }
    return ,$words
}
$files=@(Get-ChildItem (Join-Path $Strings '*.json') | Sort-Object Name)
if(-not ($files | Where-Object Name -ceq 'en.json')){throw "strings: no en.json in $Strings"}
$english=Read-Words (Join-Path $Strings 'en.json')
if($null -eq $english){throw "strings: $($errors -join '; ')"}
foreach($f in $files){
    $words=if($f.Name -ceq 'en.json'){$english}else{Read-Words $f.FullName}
    if($null -eq $words){continue}
    if($f.Name -cnotmatch '\A[a-z]{2,3}\.json\z'){$errors.Add("$($f.Name): the name is not a language's code of two or three small letters and .json (such as fr.json)")}
    if(-not $words.ContainsKey('LanguageName') -or $words['LanguageName'].Trim().Length -eq 0){$errors.Add("$($f.Name) has no LanguageName")}
    foreach($key in $words.Keys){if($words[$key] -match '[\x00-\x09\x0B\x0C\x0E-\x1F]'){$errors.Add("$($f.Name): $key has a control character")}}
    if($words.ContainsKey('Setup.ShortcutName')){
        $name=$words['Setup.ShortcutName']
        if($name.Trim().Length -eq 0 -or $name.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $name -match '\A\.+\z' -or $name -match '[. ]\z' -or $name -match '\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|\z)'){$errors.Add("$($f.Name): Setup.ShortcutName is not a file name")}
    }
    if($words.ContainsKey('XmlLanguage') -and $words['XmlLanguage'].Length -and $words['XmlLanguage'] -cnotmatch '\A[A-Za-z]{1,8}(-[A-Za-z0-9]{1,8})*\z'){$errors.Add("$($f.Name): XmlLanguage is not a language tag")}
    if($f.Name -ceq 'en.json'){continue}
    $lacks=@($english.Keys | Where-Object {-not $_.EndsWith('.one') -and -not $words.ContainsKey($_)})
    if($lacks.Count){Write-Warning "strings: $($f.Name) lacks $($lacks.Count) keys, shown in English: $($lacks -join ', ')"}
    foreach($key in $words.Keys){
        $base=if($key.EndsWith('.one')){$key.Substring(0,$key.Length-4)}else{$key}
        $model=if($english.ContainsKey($key)){$english[$key]}elseif($english.ContainsKey($base)){$english[$base]}else{$null}
        if($null -eq $model){Write-Warning "strings: $($f.Name) has $key, which en.json does not (not used)";continue}
        if($words[$key].Length -eq 0 -and $model.Length){$errors.Add("$($f.Name): $key is empty, English's is not")}
        $theirs=Get-Names $words[$key];$ours=Get-Names $model;$groups=@($forms[$base])
        $given=New-Object 'System.Collections.Generic.HashSet[string]';$given.UnionWith($ours)
        foreach($g in $groups){if($g){foreach($n in $g){[void]$given.Add($n)}}}
        foreach($n in $theirs){if(-not $given.Contains($n)){$errors.Add("$($f.Name): {$n} in $key, which the code does not give it")}}
        foreach($n in $ours){
            if($theirs.Contains($n)){continue}
            $other=@($groups | Where-Object {$_ -ccontains $n} | ForEach-Object {$_} | Where-Object {$theirs.Contains($_)})
            if(-not $other.Count){Write-Warning "strings: $($f.Name) leaves {$n} out of $key"}
        }
        if($parts -ccontains $base -and $words[$key].Split('|').Count -ne $model.Split('|').Count){$errors.Add("$($f.Name): $key has $($words[$key].Split('|').Count) parts between |, English $($model.Split('|').Count)")}
    }
}
if($errors.Count){throw ("strings: "+($errors -join "`nstrings: "))}
