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

MARKDOWN_PACKAGES=(
    "Markdig.dll|markdig.1.6.0.nupkg|5a41668881b286aa531ad37b5c9d4c88bf68da5df1cec9f128f4fce08e510bb2"
    "System.Memory.dll|system.memory.4.6.3.nupkg|26078aeb758c9ae985e8bf851f973026061da6a5eb4837204d0c2d2204c72955"
    "System.Buffers.dll|system.buffers.4.6.1.nupkg|b00451e91d016fbec091ad1e361f3a7015e1d91d4047f7e48a74455b2a673d79"
    "System.Numerics.Vectors.dll|system.numerics.vectors.4.6.1.nupkg|2bc500a86dcb02f2032d6d877f9e2d6e9e4a79080e57239b4198679d4031f2c7"
    "System.Runtime.CompilerServices.Unsafe.dll|system.runtime.compilerservices.unsafe.6.1.2.nupkg|5f6a7f53af3465f92beb6da873ebe0e496206c313313b98badee4355a6b25937"
)

MARKDOWN_DLLS=()
MISSING_OR_CORRUPT=0
for spec in "${MARKDOWN_PACKAGES[@]}"; do
    IFS='|' read -r dll pkg expected_sha <<<"$spec"
    MARKDOWN_DLLS+=("$dll")
    pkg_path="$ROOT_DIR/bin/markdown/$pkg"
    if [[ ! -f "$ROOT_DIR/bin/markdown/$dll" || ! -f "$pkg_path" ]]; then
        MISSING_OR_CORRUPT=1
        break
    fi
    if command -v sha256sum >/dev/null 2>&1; then
        actual_sha="$(sha256sum "$pkg_path" | awk '{print $1}')"
        if [[ "$actual_sha" != "$expected_sha" ]]; then
            rm -f "$pkg_path" "$ROOT_DIR/bin/markdown/$dll"
            MISSING_OR_CORRUPT=1
            break
        fi
    fi
done

if [[ "$MISSING_OR_CORRUPT" -eq 1 ]]; then
    echo "Restoring Markdig markdown assemblies..."
    PS_EXE="/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"
    RESTORE_WIN="$(wslpath -w "$ROOT_DIR/scripts/RestoreMarkdown.ps1")"
    CACHE_WIN="$(wslpath -w "$ROOT_DIR/bin/markdown")"
    "$PS_EXE" -NoProfile -NonInteractive -InputFormat None -ExecutionPolicy Bypass \
        -File "$RESTORE_WIN" -Cache "$CACHE_WIN" < /dev/null >/dev/null
fi

SOURCES_FILE="$ROOT_DIR/scripts/build-sources.txt"
if [[ ! -f "$SOURCES_FILE" ]]; then
    echo "Error: build-sources.txt not found at $SOURCES_FILE" >&2
    exit 1
fi

ROOT_WIN="$(wslpath -w "$ROOT_DIR")"
OUT_WIN="$(wslpath -w "$OUT_LINUX")"
FW_WIN='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
WPF_WIN="$FW_WIN\\WPF"

RSP_LINUX="$(mktemp "$ROOT_DIR/bin/.baton-csc.XXXXXX.rsp")"
trap 'rm -f "$RSP_LINUX"' EXIT

{
    printf '\xef\xbb\xbf'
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

    while IFS= read -r cs || [[ -n "$cs" ]]; do
        cs="${cs//$'\r'/}"
        [[ -z "${cs// /}" || "$cs" =~ ^[[:space:]]*# ]] && continue
        printf '"%s\\%s"\n' "$ROOT_WIN" "${cs//\//\\}"
    done < "$SOURCES_FILE"
} > "$RSP_LINUX"

RSP_WIN="$(wslpath -w "$RSP_LINUX")"
"$CSC" "@$RSP_WIN" < /dev/null

ls -lh "$OUT_LINUX"
