$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationFramework,System.Runtime.Serialization,System.Web.Extensions
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$exe = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path ".\bin\Baton.exe").ProviderPath))
$chatType = $exe.GetType("CollaborationChatPreview.ChatWindow", $true)
$paneType = $exe.GetType("CollaborationChatPreview.ChatPane", $true)
$msgType = $exe.GetType("CollaborationChatPreview.ChatMessage", $true)
$pane = [Activator]::CreateInstance($paneType, $true)

function Add-ItemToChat($kind,$body,$question=$null,$dispatch=$null) {
    $message = [Activator]::CreateInstance($msgType, $true)
    $message.Kind=$kind
    $message.FromUser=($kind -eq "user")
    $message.Text=$body
    if ($null -ne $question) { $message.RetryText=$question }
    if ($null -ne $dispatch) { $message.DispatchId=$dispatch }
    $message.CreatedAt=[DateTime]::UtcNow
    $pane.Messages.Add($message)
    return $message
}
$pane.Agent="Codex"
$pane.DisplayName="Peer-A"
$null=Add-ItemToChat "user" "WHAT"
$null=Add-ItemToChat "progress" "EXCLUDE_PROGRESS"
$null=Add-ItemToChat "system" "EXCLUDE_LOG"
$null=Add-ItemToChat "assistant" "FIRST_FINAL" "WHAT"
$null=Add-ItemToChat "user" "EXCLUDE_DELEGATED" $null "dispatch"
$null=Add-ItemToChat "assistant" "EXCLUDE_RESULT" "EXCLUDE_DELEGATED"
$null=Add-ItemToChat "user" "EXCLUDE_STOPPED"
$null=Add-ItemToChat "partial" "EXCLUDE_PARTIAL"
$null=Add-ItemToChat "user" "NEXT"
$null=Add-ItemToChat "assistant" "LAST_FINAL" "NEXT"
$method = $chatType.GetMethod("RecentPeerDialog", [Reflection.BindingFlags]"NonPublic,Static")
if (!$method) {throw "No desktop context reader for idle review"}
$text = $method.Invoke($null, @($pane, 12000))
Write-Output $text
if ($text.Contains("EXCLUDE") -or $text -notmatch "(?s)WHAT.*FIRST_FINAL.*NEXT.*LAST_FINAL") {throw "Wrong peer history"}
$null=Add-ItemToChat "user" "LATEST" $null "mention"
$reply=Add-ItemToChat "assistant" (("a"*50000)+"END_DECISION") "LATEST"
$reply.PeerDialogDelivered=$true
$reply.PendingDialogSteers=@("STEER")
$text = $method.Invoke($null, @($pane, 12000))
if ($text.Length -gt 12000 -or $text -notmatch "(?s)LATEST.*STEER.*END_DECISION") {throw "Wrong long history"}
Write-Output "PASS old direct dialogue, filtering, mention, steering, size limit, latest decision"
$page = $chatType.GetMethod("ReadPeerHistoryPage", [Reflection.BindingFlags]"NonPublic,Static")
if (!$page) { throw "Missing desktop history reader" }
$part = $page.Invoke($null, @($pane, 1, $null))
if ($part.Text.Length -gt 48000 -or !$part.Text.EndsWith("END_DECISION") -or !$part.NextCursor) { throw "Wrong latest page" }
$head = $page.Invoke($null, @($pane, 1, $part.NextCursor))
if (($head.Text + $part.Text) -notmatch "(?s)LATEST.*STEER.*a{50000}END_DECISION") { throw "Lost page content" }
$rest = $page.Invoke($null, @($pane, 10, $head.NextCursor))
if ($rest.NextCursor -or $rest.Text.Contains("EXCLUDE") -or $rest.Text -notmatch "(?s)WHAT.*FIRST_FINAL.*NEXT.*LAST_FINAL") { throw "Wrong earlier page" }
$pane.Messages.Clear()
$null=Add-ItemToChat "user" "OLD_USER"
$null=Add-ItemToChat "assistant" "OLD_ANSWER"
$null=Add-ItemToChat "user" "EXCLUDE_TASK" $null "dispatch"
$null=Add-ItemToChat "assistant" "EXCLUDE_TASK_ANSWER"
$null=Add-ItemToChat "user" "EXCLUDE_AMBIGUOUS"
$null=Add-ItemToChat "user" "EXCLUDE_QUEUED"
$null=Add-ItemToChat "assistant" "EXCLUDE_UNCERTAIN"
$null=Add-ItemToChat "user" "PENDING"
$reply=Add-ItemToChat "assistant" "NEW_ANSWER" "PENDING"
$reply.PendingDialogRun="pending-id"
$result=$page.Invoke($null, @($pane, 10, $null))
Write-Output $result.Text
if ($result.Text.Contains("EXCLUDE") -or $result.Text -notmatch "(?s)OLD_USER.*OLD_ANSWER.*PENDING.*NEW_ANSWER" -or $reply.PendingDialogRun -ne "pending-id") { throw "History mixed up or acknowledged" }
Write-Output "PASS history pagination, old chats, dispatch exclusion and pending sync"
