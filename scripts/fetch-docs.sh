#!/usr/bin/env bash
# 依 datasets/microsoft-docs/sources.json 下載 dotnet/docs 白名單內的 Markdown（計畫書 6.3）。
# 只抓白名單列出的檔案，並固定在 sources.json 記錄的 commit；不爬取 learn.microsoft.com。
#
# 用法：scripts/fetch-docs.sh
# 需要：git、jq
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"
TARGET="$ROOT/datasets/microsoft-docs/dotnet-docs"

command -v jq >/dev/null || { echo "❌ 需要 jq（brew install jq）" >&2; exit 1; }

REPOSITORY=$(jq -r '.repository' "$SOURCES")
REVISION=$(jq -r '.revision' "$SOURCES")

if [[ ! -d "$TARGET/.git" ]]; then
  echo "📥 建立 sparse clone：${REPOSITORY}"
  # blob:none：只在 checkout 時才下載需要的檔案內容
  git clone --quiet --filter=blob:none --no-checkout "$REPOSITORY" "$TARGET"
fi

cd "$TARGET"

# 只 checkout 白名單內的檔案（non-cone 模式，路徑以 / 開頭表示從 Repository 根目錄比對）
jq -r '.documents[].path | "/" + .' "$SOURCES" | git sparse-checkout set --no-cone --stdin

if ! git cat-file -e "${REVISION}^{commit}" 2>/dev/null; then
  echo "🔄 取得 commit ${REVISION:0:12}"
  git fetch --quiet --filter=blob:none origin "$REVISION"
fi

git -c advice.detachedHead=false checkout --quiet "$REVISION"

missing=0
while IFS= read -r path; do
  if [[ ! -f "$path" ]]; then
    echo "❌ 找不到：${path}" >&2
    missing=1
  fi
done < <(jq -r '.documents[].path' "$SOURCES")

[[ $missing -eq 0 ]] || exit 1
echo "✅ 已取得 $(jq '.documents | length' "$SOURCES") 份文件（commit ${REVISION:0:12}）→ ${TARGET#"$ROOT"/}"
