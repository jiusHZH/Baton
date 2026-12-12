$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationFramework,System.Runtime.Serialization,System.Web.Extensions
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$exe = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path ".\bin\Baton.exe").ProviderPath))
$paneType = $exe.GetType("CollaborationChatPreview.ChatPane", $true)
$pane = [Activator]::CreateInstance($paneType, $true)


if ($exe.GetName().Version -lt [version]"1.2.0.0") { throw "Missing capability upgrade" }
$pane.Agent="Codex"
$pane.Id="a"
$pane.DisplayName="Peer"
$viewType=$exe.GetType("CollaborationChatPreview.PaneView",$true)
$ctor=$viewType.GetConstructors()[0]
$onSend = { param($view,$inputMessage) $script:result=$inputMessage } -as $ctor.GetParameters()[1].ParameterType
$view=$ctor.Invoke(@($pane,$onSend,$null,$null,".",$null,$null,".",$null))
$send=$view.Container.FindName("SendButton")
$steer=$view.Container.FindName("SteerButton")
$view.Composer.Text="Test message"
if (!$send.IsEnabled -or $steer.Visibility -ne "Collapsed") { throw "Unexpected idle state" }
$view.SetBusy($true)
if (!$steer.IsEnabled -or $steer.Visibility -ne "Visible") {throw "No steer control"}
$send.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
if (!$result -or $result.Steer) {throw "Incorrect queue input"}
$steer.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
if (!$result.Steer) {throw "Incorrect steer input"}
$view.SetBusy($false)
$pane.Agent="Antigravity"
$view.SetBusy($true)
if ($steer.Visibility -ne "Collapsed" -or !$send.IsEnabled) {throw "Unexpected ACP steer control"}
Write-Output "PASS WPF pane clicks and visibility"

$view.SetBusy($false)
$pane.SessionId="original"
$msgType=$exe.GetType("CollaborationChatPreview.ChatMessage",$true)
function Add-Bubble($kind,$body,$question) {
    $msg=[Activator]::CreateInstance($msgType,$true)
    $msg.Text=$body
    $msg.Kind=$kind
    $msg.FromUser=($kind -eq "user")
    $msg.CreatedAt=[DateTime]::UtcNow
    if ($null -ne $question) { $msg.RetryText=$question }
    $pane.Messages.Add($msg)
    return $msg
}
$original=Add-Bubble "user" "original question"
$null=Add-Bubble "assistant" "answer" "original question"
$null=Add-Bubble "assistant" "wake reply" ""
$null=Add-Bubble "assistant" "legacy reply"
$null=Add-Bubble "" "reply before Kind was stored"
$view=$ctor.Invoke(@($pane,$onSend,$null,$null,".",$onSend,$null,".",$null))
$cancel=$view.Container.FindName("CancelEditButton")
if (!$cancel) {throw "Missing cancel edit action"}
$view.Composer.Text="unsent draft"
$view.BeginEdit($original)
if ($pane.Messages.Count -ne 5 -or $view.Composer.Text -ne "original question" -or $cancel.Visibility -ne "Visible") { throw "Destructive edit preview" }
$view.Composer.Text="replacement"
$cancel.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
if ($pane.EditDraft -or $pane.Messages.Count -ne 5 -or $pane.SessionId -ne "original" -or $view.Composer.Text -ne "unsent draft") {throw "Cancel did not restore original state"}
$messages=$view.Container.FindName("Messages")
foreach ($i in 1..4) {
    $actions=$messages.Children[$i].Children | Where-Object { $_ -is [Windows.Controls.WrapPanel] }
    if ($actions.Children.Count -ne 2 -or !$actions.Children[1].IsEnabled) { throw "Missing regenerate icon after copy" }
    $actions.Children[1].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    if (!$result.HasContent -or (($i -eq 1) -ne ($result.Text -eq "original question"))) { throw "Wrong retry input" }
}
$view.BeginEdit($original)
$stream = New-Object IO.MemoryStream
$serializer = New-Object Runtime.Serialization.Json.DataContractJsonSerializer($paneType)
$serializer.WriteObject($stream,$pane)
$stream.Position = 0
$loaded = $serializer.ReadObject($stream)
$restoredView=$ctor.Invoke(@($loaded,$onSend,$null,$null,".",$onSend,$null,".",$null))
if (!$restoredView.CancelEdit() -or $loaded.Messages.Count -ne 5 -or $loaded.SessionId -ne "original") {throw "Restoring an edit duplicated or lost messages"}
$view.CommitEdit()
if ($pane.Messages.Count -ne 0 -or $pane.EditDraft -or $pane.SessionId -or $view.Composer.Text -ne "unsent draft") { throw "Edited turn did not replace the right messages" }
Write-Output "PASS reversible edit, draft recovery, commit, normal, wake and legacy reply actions"
