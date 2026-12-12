$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationFramework,System.Runtime.Serialization,System.Web.Extensions
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$exe = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path ".\bin\Baton.exe").ProviderPath))
$paneType = $exe.GetType("CollaborationChatPreview.ChatPane", $true)
$pane = [Activator]::CreateInstance($paneType, $true)
$pane.Agent="Codex"
$pane.Id="a"
$pane.DisplayName="Peer"
$viewType=$exe.GetType("CollaborationChatPreview.PaneView",$true)
$ctor=$viewType.GetConstructors()[0]
$onSend = { param($view,$inputMessage) $script:result=$inputMessage } -as $ctor.GetParameters()[1].ParameterType
$view=$ctor.Invoke(@($pane,$onSend,$null,$null,".",$null,$null,".",$null))
$editor=$view.Composer
$editor.Text=("a"*48)+"`n`n"+("b"*29)
$view.Container.Measure([Windows.Size]::new(1160,700))
$view.Container.Arrange([Windows.Rect]::new(0,0,1160,700))
$view.Container.UpdateLayout()
# Walk line boundaries with the same forward bias as the WPF composition adorner.
# Stop at the first stalled pointer instead of reproducing the unbounded loop.
$flags=[Reflection.BindingFlags]"Public,NonPublic,Instance"
$pf=[Windows.Controls.TextBox].Assembly
$ti=$pf.GetType("System.Windows.Documents.ITextPointer",$true)
$vi=$pf.GetType("System.Windows.Documents.ITextView",$true)
$ci=$pf.GetType("System.Windows.Documents.ITextContainer",$true)
$te=[Windows.Controls.Primitives.TextBoxBase].GetProperty("TextEditor",$flags).GetValue($editor,$null)
$tv=$te.GetType().GetProperty("TextView",$flags).GetValue($te,$null)
$tc=$vi.GetProperty("TextContainer",$flags).GetValue($tv,$null)
$ptr=$ci.GetProperty("Start",$flags).GetValue($tc,$null)
$forward=[Windows.Documents.LogicalDirection]::Forward
$context=$ti.GetMethod("GetPointerContext",$flags)
$next=$ti.GetMethod("GetNextContextPosition",$flags)
$create=$ti.GetMethod("CreatePointer",[type[]]@([Windows.Documents.LogicalDirection]))
$offset=$ti.GetProperty("Offset",$flags)
$lines=0
$iterations=0
while ($null -ne $ptr) {
    if (++$iterations -gt 256) { throw "Traversal did not converge" }
    $kind=$context.Invoke($ptr,@($forward)).ToString()
    if ($kind -eq "None") {break}
    if ($kind -ne "Text") {
        $ptr=$next.Invoke($ptr,@($forward))
        continue
    }
    $from=$offset.GetValue($ptr,$null)
    $range=$vi.GetMethod("GetLineRange",$flags).Invoke($tv,@($ptr))
    $last=$range.GetType().GetProperty("End",$flags).GetValue($range,$null)
    $ptr=$create.Invoke($last,@($forward))
    $to=$offset.GetValue($ptr,$null)
    if ($to -le $from) {throw "IME composition stalled at offset $from"}
    $lines++
}
if ($lines -lt 2) {throw "Missing composition lines"}
Write-Output "PASS multiline IME traversal"
$crlf="`r`n"
foreach($s in @("","one","a`n`nb","abc`n","`n","`n`nend`n`n","测试中文🙂`r`n下一行","abc`rxyz")){
  $editor.Text=$s
  $expected=$s.Replace($crlf,"`n").Replace("`r","`n")
  $actual=$editor.Text.Replace($crlf,"`n")
  if ($actual -cne $expected){throw "Text round-trip expected $($expected.Length) actual $($actual.Length) [$actual]"}
  $editor.MoveToEnd()
  if($editor.CaretIndex -ne $editor.Text.Length){throw "caret mismatch"}
}
$editor.Text="@Co"
$editor.MoveToEnd()
$editor.ReplaceMention(3,"@Codex ")
if($editor.Text -ne "@Codex " -or $editor.CaretIndex -ne 7){throw "Mention incorrect"}
$testData=New-Object Windows.DataObject
$testData.SetData([Windows.DataFormats]::UnicodeText,"shown")
$testData.SetData("CollaborationChat.MarkdownSource","**markdown**")
$paste=[Windows.DataObjectPastingEventArgs]::new($testData,$false,[Windows.DataFormats]::UnicodeText)
$editor.RaiseEvent($paste)
if($paste.DataObject.GetData([Windows.DataFormats]::UnicodeText) -ne "**markdown**"){throw "wrong paste source"}
Write-Output "PASS plain text, line breaks, caret, mention, original Markdown"
