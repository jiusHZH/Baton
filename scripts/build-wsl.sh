#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
OUT_LINUX="${1:-$ROOT_DIR/bin/Baton.exe}"

CSC="/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
if [[ ! -x "$CSC" ]]; then
    echo "Error: Windows .NET Framework 4.8 csc.exe not found at $CSC" >&2
    exit 1
fi

if ! command -v wslpath >/dev/null 2>&1; then
    echo "Error: wslpath not found (this script must be run inside WSL2 with Windows interop enabled)." >&2
    exit 1
fi

mkdir -p "$(dirname "$OUT_LINUX")" "$ROOT_DIR/bin/markdown"

MARKDOWN_DLLS=(
    "Markdig.dll"
    "System.Memory.dll"
    "System.Buffers.dll"
    "System.Numerics.Vectors.dll"
    "System.Runtime.CompilerServices.Unsafe.dll"
)

MISSING_DLL=0
for dll in "${MARKDOWN_DLLS[@]}"; do
    if [[ ! -f "$ROOT_DIR/bin/markdown/$dll" ]]; then
        MISSING_DLL=1
        break
    fi
done

if [[ "$MISSING_DLL" -eq 1 ]]; then
    echo "Restoring Markdig markdown assemblies..."
    PS_EXE="/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"
    RESTORE_WIN="$(wslpath -w "$ROOT_DIR/scripts/RestoreMarkdown.ps1")"
    CACHE_WIN="$(wslpath -w "$ROOT_DIR/bin/markdown")"
    "$PS_EXE" -NoProfile -NonInteractive -InputFormat None -ExecutionPolicy Bypass \
        -File "$RESTORE_WIN" -Cache "$CACHE_WIN" < /dev/null >/dev/null
fi

ROOT_WIN="$(wslpath -w "$ROOT_DIR")"
OUT_WIN="$(wslpath -w "$OUT_LINUX")"
FW_WIN='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
WPF_WIN="$FW_WIN\\WPF"

RSP_LINUX="$ROOT_DIR/bin/.baton-csc.rsp"
trap 'rm -f "$RSP_LINUX"' EXIT

{
    printf '%s\n' '/nologo'
    printf '%s\n' '/target:winexe'
    printf '%s\n' '/platform:anycpu'
    printf '%s\n' '/optimize+'
    printf '%s\n' '/codepage:65001'
    printf '/out:"%s"\n' "$OUT_WIN"
    printf '/reference:"%s\\WindowsBase.dll"\n' "$WPF_WIN"
    printf '/reference:"%s\\PresentationCore.dll"\n' "$WPF_WIN"
    printf '/reference:"%s\\PresentationFramework.dll"\n' "$WPF_WIN"
    printf '/reference:"%s\\System.Xaml.dll"\n' "$FW_WIN"
    printf '/reference:"%s\\System.Runtime.Serialization.dll"\n' "$FW_WIN"
    printf '/reference:"%s\\System.Web.Extensions.dll"\n' "$FW_WIN"
    printf '/reference:"%s\\System.Windows.Forms.dll"\n' "$FW_WIN"
    printf '/reference:"%s\\System.Drawing.dll"\n' "$FW_WIN"
    printf '/win32manifest:"%s\\src\\Preview.manifest"\n' "$ROOT_WIN"
    printf '/win32icon:"%s\\assets\\Baton.ico"\n' "$ROOT_WIN"
    printf '/resource:"%s\\assets\\Baton.ico",Baton.ico\n' "$ROOT_WIN"
    printf '/resource:"%s\\assets\\deepseek.png",DeepSeek.png\n' "$ROOT_WIN"
    printf '/resource:"%s\\src\\Preview.xaml",Preview.xaml\n' "$ROOT_WIN"
    printf '/resource:"%s\\src\\Pane.xaml",Pane.xaml\n' "$ROOT_WIN"
    printf '/resource:"%s\\src\\AgentBridge.cjs",AgentBridge.cjs\n' "$ROOT_WIN"
    printf '/resource:"%s\\docs\\MarkdownNotices.txt",Markdown.Notices.txt\n' "$ROOT_WIN"

    for dll in "${MARKDOWN_DLLS[@]}"; do
        printf '/reference:"%s\\bin\\markdown\\%s"\n' "$ROOT_WIN" "$dll"
        printf '/resource:"%s\\bin\\markdown\\%s",Markdown.%s\n' "$ROOT_WIN" "$dll" "$dll"
    done

    CS_FILES=(
        "src/Preview.cs"
        "src/PaneView.cs"
        "src/SplitWorkspace.cs"
        "src/NodeEdgeLayer.cs"
        "src/NodeCanvasWorkspace.cs"
        "src/LiveBridge.cs"
        "src/ChatLive.cs"
        "src/AgentSettings.cs"
        "src/AgentCatalog.cs"
        "src/AgentInventory.cs"
        "src/EmbeddedLibraries.cs"
        "src/MarkdownFlow.cs"
        "src/MessageBubble.cs"
        "src/ChatClipboard.cs"
        "src/UiIcons.cs"
        "src/NativeFolderPicker.cs"
        "src/SurfaceMenus.cs"
        "src/SurfaceDialog.cs"
        "src/SshConfigDiscovery.cs"
        "src/SshConfigDialog.cs"
        "src/OrchestratorPolicyDialog.cs"
        "src/WorktreeDiffDialog.cs"
        "src/NativeAgentPrograms.cs"
        "src/AgentLauncher.cs"
        "src/LaunchPathEditor.cs"
        "src/StateStore.cs"
        "src/AssemblyInfo.cs"
    )
    for cs in "${CS_FILES[@]}"; do
        printf '"%s\\%s"\n' "$ROOT_WIN" "${cs//\//\\}"
    done
} > "$RSP_LINUX"

RSP_WIN="$(wslpath -w "$RSP_LINUX")"
"$CSC" "@$RSP_WIN" < /dev/null

ls -lh "$OUT_LINUX"
