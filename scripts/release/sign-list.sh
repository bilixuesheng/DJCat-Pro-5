#!/bin/bash
# 给一个目录里的 ZIP 和安装包列出 SHA256SUMS.txt，用发布密钥签名，再用打进客户端的公钥验证一遍。
# 用法：RELEASE_SIGNING_KEY=<PEM 私钥> sign-list.sh <目录> [公钥]
set -euo pipefail
public=$(realpath "${2:-$(dirname "$0")/../../app/assets/release-key.pem}")
cd "$1"
key=$(mktemp)
trap 'rm -f "$key" signature' EXIT
printf '%s\n' "${RELEASE_SIGNING_KEY:?没有设置 Secret RELEASE_SIGNING_KEY}" > "$key"
sha256sum -- *.zip *.exe > SHA256SUMS.txt
openssl dgst -sha256 -sign "$key" -out signature SHA256SUMS.txt
openssl dgst -sha256 -verify "$public" -signature signature SHA256SUMS.txt
base64 -w0 signature > SHA256SUMS.txt.sig
