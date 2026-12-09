#!/usr/bin/env bash
# 依 datasets/microsoft-docs/sources.json 下載官方 GitHub Repository 白名單內的 Markdown（計畫書 6.3）。
# 每個 Repository 各自固定在 sources.json 記錄的 commit，只抓白名單列出的檔案；不爬取 learn.microsoft.com。
#
# 用法：scripts/fetch-docs.sh
# 需要：git、jq
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"

command -v jq >/dev/null || { echo "❌ 需要 jq（brew install jq）" >&2; exit 1; }

missing=0
while IFS=$'\t' read -r name url revision directory; do
  target="$ROOT/datasets/microsoft-docs/$directory"

  if [[ ! -d "$target/.git" ]]; then
    echo "📥 建立 sparse clone：${name}"
    git init --quiet "$target"
    git -C "$target" remote add origin "$url"
  fi

  # 只 checkout 這個 Repository 在白名單內的檔案（non-cone 模式，路徑以 / 開頭表示從 Repository 根目錄比對）
  jq -r --arg repo "$name" '.documents[] | select(.repository == $repo) | "/" + .path' "$SOURCES" \
    | git -C "$target" sparse-checkout set --no-cone --stdin

  if ! git -C "$target" cat-file -e "${revision}^{commit}" 2>/dev/null; then
    echo "🔄 取得 ${name} commit ${revision:0:12}"
    # depth 1 + blob:none：只下載這個 commit，而且只在 checkout 時才下載需要的檔案內容
    git -C "$target" fetch --quiet --depth 1 --filter=blob:none origin "$revision"
  fi

  git -C "$target" -c advice.detachedHead=false checkout --quiet "$revision"

  count=0
  while IFS= read -r path; do
    count=$((count + 1))
    if [[ ! -f "$target/$path" ]]; then
      echo "❌ 找不到：${name}/${path}" >&2
      missing=1
    fi
  done < <(jq -r --arg repo "$name" '.documents[] | select(.repository == $repo) | .path' "$SOURCES")

  echo "✅ ${name}：${count} 份文件（commit ${revision:0:12}）→ datasets/microsoft-docs/${directory}"
done < <(jq -r '.repositories[] | [.name, .url, .revision, .directory] | @tsv' "$SOURCES")

[[ $missing -eq 0 ]] || exit 1
