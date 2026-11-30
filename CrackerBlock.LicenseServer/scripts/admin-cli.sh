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
  *)
    echo "CrackerBlock Localhost-Only Admin CLI (runs via SSH/SSM on 127.0.0.1:5051)"
    echo "Commands:"
    echo "  $0 stats                                           Show license & revenue stats"
    echo "  $0 pubkey                                          Show pinned Ed25519 public key"
    echo "  $0 issue <plan_code> <email> [notes]               Issue manual license (e.g. lifetime_1pc)"
    echo "  $0 revoke <licenseIdOrPrefix> <reason>             Revoke a license immediately"
    echo "  $0 keygen                                          Generate a fresh Ed25519 keypair"
    ;;
esac
