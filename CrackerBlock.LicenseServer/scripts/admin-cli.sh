#!/usr/bin/env bash
# Localhost-only SSH/SSM Admin CLI (never exposed to the internet)
set -euo pipefail

BASE="http://127.0.0.1:5051/admin"
CMD="${1:-help}"

case "$CMD" in
  stats)
    curl -fsS "$BASE/stats" | python3 -m json.tool
    ;;
  pubkey)
    curl -fsS "$BASE/public-key" | python3 -m json.tool
    ;;
  issue)
    PLAN="${2:?Usage: $0 issue <plan_code> <email> [notes]}"
    EMAIL="${3:?Usage: $0 issue <plan_code> <email> [notes]}"
    NOTES="${4:-Manual Bank Transfer}"
    curl -fsS -X POST "$BASE/licenses" \
      -H "Content-Type: application/json" \
      -d "{\"planCode\":\"$PLAN\",\"customerEmail\":\"$EMAIL\",\"notes\":\"$NOTES\"}" | python3 -m json.tool
    ;;
  revoke)
    ID="${2:?Usage: $0 revoke <licenseIdOrPrefix> <reason>}"
    REASON="${3:-Revoked by admin}"
    curl -fsS -X POST "$BASE/revoke" \
      -H "Content-Type: application/json" \
      -d "{\"licenseIdOrPrefix\":\"$ID\",\"reason\":\"$REASON\"}" | python3 -m json.tool
    ;;
  keygen)
    curl -fsS -X POST "$BASE/keygen" | python3 -m json.tool
    ;;
  feedback)
    LIMIT="${2:-30}"
    curl -fsS "$BASE/feedback?limit=$LIMIT" | python3 -m json.tool
    ;;
  release)
    curl -fsS "$BASE/release" | python3 -m json.tool
    ;;
  set-release)
    VER="${2:?Usage: $0 set-release <version> <download_url> <sha256> <notes> [mandatory:false]}"
    URL="${3:?Usage: $0 set-release <version> <download_url> <sha256> <notes> [mandatory:false]}"
    SHA="${4:-}"
    NOTES="${5:-Bug fixes and improvements}"
    MAND="${6:-false}"
    python3 -c 'import json,sys; print(json.dumps({"latestVersion":sys.argv[1],"downloadUrl":sys.argv[2],"sha256":sys.argv[3],"releaseNotes":sys.argv[4],"isMandatory":sys.argv[5].lower()=="true"}))' "$VER" "$URL" "$SHA" "$NOTES" "$MAND" \
      | curl -fsS -X POST "$BASE/release" -H "Content-Type: application/json" --data-binary @- | python3 -m json.tool
    ;;
  *)
    echo "CrackerBlock Localhost-Only Admin CLI (runs via SSH/SSM on 127.0.0.1:5051)"
    echo "Commands:"
    echo "  $0 stats                                                     Show license & revenue stats"
    echo "  $0 pubkey                                                    Show pinned Ed25519 public key"
    echo "  $0 issue <plan_code> <email> [notes]                         Issue manual license (e.g. lifetime_1pc)"
    echo "  $0 revoke <licenseIdOrPrefix> <reason>                       Revoke a license immediately"
    echo "  $0 keygen                                                    Generate a fresh Ed25519 keypair"
    echo "  $0 feedback [limit]                                          Read submitted user feedback"
    echo "  $0 release                                                   View active published release info"
    echo "  $0 set-release <ver> <url> <sha256> <notes> [mandatory]      Publish an update to all users"
    ;;
esac
