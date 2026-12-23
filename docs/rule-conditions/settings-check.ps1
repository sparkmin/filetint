param($Exe,$Out)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @"
using System;using System.Runtime.InteropServices;
public class W{
 [DllImport("user32")]public static extern bool SetProcessDPIAware();
 [DllImport("user32")]public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 public struct RECT{public int L,T,R,B;}
 public static void Shot(IntPtr h,string path){RECT r;GetWindowRect(h,out r);
  using(var b=new System.Drawing.Bitmap(r.R-r.L,r.B-r.T)){using(var g=System.Drawing.Graphics.FromImage(b)){var dc=g.GetHdc();PrintWindow(h,dc,2);g.ReleaseHdc(dc);}b.Save(path);}}
}
"@
[void][W]::SetProcessDPIAware()
New-Item -ItemType Directory $Out -Force|Out-Null
$ini=Join-Path $env:LOCALAPPDATA 'FileTint\rules.ini'
$hadDir=Test-Path (Join-Path $env:LOCALAPPDATA 'FileTint')
"host FileTint folder existed before: $hadDir"
if($hadDir){throw 'host FileTint folder exists: not touching it'}
function Start-App{
 $script:app=Start-Process $Exe -PassThru
 for($i=0;$i -lt 80;$i++){$app.Refresh();if($app.MainWindowHandle -ne 0){break};Start-Sleep -Milliseconds 100}
 $script:root=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle);Start-Sleep -Milliseconds 500
}
function C($id){$c=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,$id);$e=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$c);if(!$e){throw "missing $id"};$e}
function Click($id){(C $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke();Start-Sleep -Milliseconds 200}
function SetText($id,$t){(C $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($t);Start-Sleep -Milliseconds 100}
function Val($id){(C $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value}
function Checked($id){(C $id).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState}
function SetCheck($id,$on){$p=(C $id).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern);if(($p.Current.ToggleState -eq 'On') -ne $on){$p.Toggle();Start-Sleep -Milliseconds 150}}
function Choose($id,$name){$cb=C $id;$cb.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand();Start-Sleep -Milliseconds 200
 $c=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,$name);$it=$cb.FindFirst([Windows.Automation.TreeScope]::Descendants,$c);if(!$it){throw "no item $name in $id"}
 $it.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select();$cb.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse();Start-Sleep -Milliseconds 150}
function Sel($id){$s=(C $id).GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection();if($s){$s[0].Current.Name}else{''}}
function Status{(C 'Status').Current.Name}
function Hint{(C 'DateHint').Current.Name}
function Apply{(C 'Apply').Current.IsEnabled}
function Enabled($id){(C $id).Current.IsEnabled}
function Shot($n){[W]::Shot($app.MainWindowHandle,"$Out\$n.png")}
function Close-App{$root.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close();if(!$app.WaitForExit(4000)){throw 'did not exit'}}
function Disk{if(Test-Path $ini){([IO.File]::ReadAllText($ini) -replace "`r`n",' | ')}else{'(no file)'}}

Start-App
Shot '1-empty'
Click 'Add'
"after add: name=$(Checked 'UseName') date=$(Checked 'UseDate') size=$(Checked 'UseSize') days='$(Val 'Days')' mode='$(Sel 'DateMode')' size='$(Val 'SizeValue')' unit='$(Sel 'SizeUnit')' sizemode='$(Sel 'SizeMode')' daysEnabled=$(Enabled 'Days') apply=$(Apply) status='$(Status)'"
SetText 'Keyword' '정산';SetText 'Hex' '#B6EADA';SetCheck 'UseDate' $true
"name+date: hint='$(Hint)' daysEnabled=$(Enabled 'Days') sizeEnabled=$(Enabled 'SizeValue') apply=$(Apply) status='$(Status)'"
Shot '2-name-date'
SetText 'Days' '7일'
"days 7일: hint='$(Hint)' apply=$(Apply) status='$(Status)'"
Shot '3-error-days'
SetText 'Days' '7';SetCheck 'UseName' $false;SetCheck 'UseDate' $false
"all off: apply=$(Apply) status='$(Status)' keywordEnabled=$(Enabled 'Keyword')"
Shot '4-error-none'
SetCheck 'UseName' $true;SetCheck 'UseDate' $true;SetCheck 'UseSize' $true;SetText 'SizeValue' '500'
"size on: apply=$(Apply) status='$(Status)'"
SetText 'SizeValue' '0';"size 0: apply=$(Apply) status='$(Status)'";SetText 'SizeValue' '500'
Click 'Apply'
"saved: status='$(Status)' delete=$((C 'Delete').Current.IsOffscreen -eq $false) disk=$(Disk)"
Close-App
Start-App
"reopen: keyword='$(Val 'Keyword')' name=$(Checked 'UseName') date=$(Checked 'UseDate') days='$(Val 'Days')' mode='$(Sel 'DateMode')' size=$(Checked 'UseSize') value='$(Val 'SizeValue')' unit='$(Sel 'SizeUnit')' sizemode='$(Sel 'SizeMode')' apply=$(Apply) hint='$(Hint)'"
Shot '5-reopen'
SetCheck 'UseName' $false;Choose 'DateMode' '보다 전에 수정';SetText 'Days' '30';Choose 'SizeUnit' 'GB';Choose 'SizeMode' '이하';SetText 'SizeValue' '1'
"before+max: hint='$(Hint)' apply=$(Apply)"
Click 'Apply'
"saved2: disk=$(Disk)"
Close-App
Start-App
"reopen2: keyword='$(Val 'Keyword')' name=$(Checked 'UseName') keywordEnabled=$(Enabled 'Keyword') date=$(Checked 'UseDate') days='$(Val 'Days')' mode='$(Sel 'DateMode')' value='$(Val 'SizeValue')' unit='$(Sel 'SizeUnit')' sizemode='$(Sel 'SizeMode')' apply=$(Apply)"
Shot '6-reopen-date-size'
SetCheck 'UseName' $true;SetText 'Keyword' '정산';SetCheck 'UseDate' $false;SetCheck 'UseSize' $false
Click 'Apply'
"name only: disk=$(Disk)"
Click 'Delete'
"deleted: disk=$(Disk) emptyShown=$((C 'Add').Current.IsOffscreen -eq $false)"
Close-App
Remove-Item (Join-Path $env:LOCALAPPDATA 'FileTint') -Recurse -Force
"host FileTint folder removed: $(!(Test-Path (Join-Path $env:LOCALAPPDATA 'FileTint')))"
