#!/bin/sh
# Incremental credential / privacy scan.
#
#   ./.githooks/secret-scan.sh                # staged changes (pre-commit)
#   ./.githooks/secret-scan.sh --history [N]  # last N commits (default: all)
#
# Only the lines added by the change under review are checked, so a commit
# that has already been reviewed is never rescanned. Patterns live in
# secret-rules.txt; reviewed false positives go to secret-allow.txt.
#
# Bypass a false positive with .githooks/secret-allow.txt (preferred) or, as a
# last resort, SKIP_SECRET_CHECK=1 git commit ...
set -u

root=$(git rev-parse --show-toplevel 2>/dev/null) || {
    echo "secret-scan: not inside a git repository" >&2
    exit 2
}
cd "$root" || exit 2

mode=${1:---staged}
count=${2:-}
awk_script="$root/.githooks/diff-lines.awk"
allow_file="$root/.githooks/secret-allow.txt"
rules_file="$root/.githooks/secret-rules.txt"

for required in "$awk_script" "$rules_file"; do
    [ -f "$required" ] || {
        echo "secret-scan: missing $required" >&2
        exit 2
    }
done

work=$(mktemp "${TMPDIR:-/tmp}/secretscan.XXXXXX") || exit 2
filtered=$(mktemp "${TMPDIR:-/tmp}/secretscan.XXXXXX") || exit 2
allow_tmp=$(mktemp "${TMPDIR:-/tmp}/secretscan.XXXXXX") || exit 2
trap 'rm -f "$work" "$filtered" "$allow_tmp"' EXIT INT TERM

: > "$allow_tmp"
if [ -f "$allow_file" ]; then
    grep -Ev '^[[:space:]]*(#|$)' "$allow_file" > "$allow_tmp" 2>/dev/null || true
fi

case "$mode" in
    --staged)
        git diff --cached --unified=0 --no-color --no-ext-diff \
            --diff-filter=ACMR | awk -v prefix="" -f "$awk_script" > "$work"
        ;;
    --history)
        range=HEAD
        if [ -n "$count" ] && [ "$count" -gt 0 ] 2>/dev/null; then
            range="HEAD~$count..HEAD"
        fi
        : > "$work"
        for rev in $(git rev-list "$range"); do
            git show --format= --unified=0 --no-color --no-ext-diff "$rev" \
                | awk -v prefix="$rev:" -f "$awk_script" >> "$work"
        done
        ;;
    *)
        echo "usage: $0 [--staged|--history [N]]" >&2
        exit 2
        ;;
esac

if [ ! -s "$work" ]; then
    exit 0
fi

if [ -s "$allow_tmp" ]; then
    grep -Evf "$allow_tmp" "$work" > "$filtered" 2>/dev/null || true
else
    cp "$work" "$filtered"
fi

if [ ! -s "$filtered" ]; then
    exit 0
fi

hits=0
while IFS='|' read -r name pattern; do
    case "$name" in
        ''|'#'*) continue ;;
    esac
    [ -n "$pattern" ] || continue
    if grep -Eaiq -- "$pattern" "$filtered"; then
        hits=$((hits + 1))
        echo "[secret-scan] $name" >&2
        grep -Eai -- "$pattern" "$filtered" | cut -c1-240 | sed 's/^/    /' >&2
    fi
done < "$rules_file"

if [ "$hits" -gt 0 ]; then
    echo "[secret-scan] blocked: $hits rule(s) matched added lines." >&2
    echo "[secret-scan] Fix the value, or add a reviewed regex to .githooks/secret-allow.txt." >&2
    echo "[secret-scan] Emergency bypass: SKIP_SECRET_CHECK=1 git commit ..." >&2
    exit 1
fi

exit 0
