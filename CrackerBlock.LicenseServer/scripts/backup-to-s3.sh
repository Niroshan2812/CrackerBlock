#!/usr/bin/env bash
# Daily encrypted SQLCipher backup to AWS S3 (add to crontab: 0 3 * * * /path/to/backup-to-s3.sh)
set -euo pipefail

BUCKET="${CB_BACKUP_S3_BUCKET:?Set CB_BACKUP_S3_BUCKET env var}"
DB_FILE="${1:-./data/cb_licenses.db}"
STAMP=$(date -u +"%Y%m%dT%H%M%SZ")
TMP_COPY="/tmp/cb_licenses_${STAMP}.db"

if [ ! -f "$DB_FILE" ]; then
    echo "Encrypted DB not found at $DB_FILE"
    exit 1
fi

cp "$DB_FILE" "$TMP_COPY"
aws s3 cp "$TMP_COPY" "s3://${BUCKET}/crackerblock-backups/cb_licenses_${STAMP}.db" --sse AES256
rm -f "$TMP_COPY"
echo "Encrypted SQLCipher backup uploaded: cb_licenses_${STAMP}.db"
