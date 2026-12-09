# Turns a unified diff (stdin) into "path:line:content" entries for added lines.
# Binary diffs have no leading '+' lines, so they are skipped automatically.
# Inline rules only reject scanned files via .githooks/secret-rules.txt.
BEGIN { file = ""; newline = 0 }
/^diff --git / { file = ""; next }
/^\+\+\+ / {
    file = $2
    sub(/^b\//, "", file)
    if (file == "/dev/null" || file == "") { file = "" }
    next
}
/^@@ / {
    if (match($0, /\+[0-9]+/)) {
        newline = substr($0, RSTART + 1, RLENGTH - 1) + 0
    }
    next
}
/^\+/ {
    if (file != "") {
        print prefix file ":" newline ":" substr($0, 2)
        newline++
    }
    next
}
