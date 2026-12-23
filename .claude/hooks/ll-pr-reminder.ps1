# ll-pr-reminder.ps1
#
# Warn-only reminder hook for Living Landscapes. Runs before Claude runs a shell command (PreToolUse: Bash, PowerShell).
# When the command opens or readies a pull request (`gh pr create`, `gh pr ready`) and the command text does not mention
# the heading "Architect review", it hands Claude a short plain-English reminder to run /architect-review first and put
# the verdict in the PR description. It NEVER blocks: it always exits 0, it never edits or deletes anything, it never
# touches the network, and any failure inside it is swallowed silently.
#
# It reads only the JSON on standard input. It writes only one JSON object on standard output (the reminder), or nothing.
# Documentation-only pull requests may skip the review (see .claude/skills/architect-review/SKILL.md); the reminder says so.

$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $evt = $raw | ConvertFrom-Json
    if ([string]$evt.tool_name -notin @('Bash', 'PowerShell')) { exit 0 }
    $cmd = [string]$evt.tool_input.command
    if ($cmd -notmatch '(?i)\bgh\s+pr\s+(create|ready)\b') { exit 0 }
    if ($cmd -match '(?i)architect review') { exit 0 }

    $text = "Living Landscapes watchdog (warning only, nothing was blocked): you are about to open or ready a pull request " +
        "and its text does not mention an 'Architect review'. If the change touches code under Source/ or data under 1.7/, " +
        "run /architect-review on your diff first, fix any blocking finding (or ask the owner for anything that is their decision), " +
        "and put the verdict in the PR description under the heading 'Architect review'. A documentation-only change may skip it " +
        "if the description says 'architect review skipped: no code or data changed'."
    $out = @{ hookSpecificOutput = @{ hookEventName = 'PreToolUse'; additionalContext = $text } }
    [Console]::Out.Write(($out | ConvertTo-Json -Depth 5 -Compress))
}
catch {
    # A hook must never get in the way.
}
exit 0
