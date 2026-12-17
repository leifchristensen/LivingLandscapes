# ll-watchdog.ps1
#
# Warn-only watchdog hook for Living Landscapes. Runs after Claude edits or writes a file (PostToolUse: Edit, Write,
# MultiEdit). It reads the tool call from standard input, looks at the lines that call added, and may hand Claude a short
# plain-English reminder. It NEVER blocks: it always exits 0, it never edits or deletes anything, it never touches the
# network, and any failure inside it is swallowed silently.
#
# It reads only: the JSON on standard input, and (through `git show HEAD:<file>`) the committed copy of the edited file.
# It writes only: one JSON object on standard output (the reminder), or nothing.
#
# Checks (the architect agent in .claude/agents/architect.md does the full review; these are tripwires):
#   W1  an existing line of Source/LivingLandscapes/Principles.cs was changed or removed (equations and defaults there
#       need the owner's approval; adding a new function is fine)
#   W2  a test lost assertions or got a skip/ignore marker compared with the committed copy (never weaken a test)
#   W3  a new number-valued constant (const or static readonly) outside Principles.cs and the tests (a fixed threshold,
#       cap or limit is a rule: it needs a tracked issue or the owner's authorization)
#   W4  a height, elevation or relief comparison written in double precision (terrain-core comparisons use the ...Float
#       versions in single precision, issue 262)

$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $evt = $raw | ConvertFrom-Json
    $tool = [string]$evt.tool_name
    if ($tool -notin @('Edit', 'Write', 'MultiEdit')) { exit 0 }

    $path = ([string]$evt.tool_input.file_path) -replace '\\', '/'
    if ($path -notmatch '\.cs$') { exit 0 }
    if ($path -notmatch '/Source/') { exit 0 }

    # Lines this tool call added (new text) and lines it replaced (old text).
    $newText = ''
    $oldText = ''
    if ($tool -eq 'Write') {
        $newText = [string]$evt.tool_input.content
    }
    elseif ($tool -eq 'Edit') {
        $newText = [string]$evt.tool_input.new_string
        $oldText = [string]$evt.tool_input.old_string
    }
    else {
        foreach ($e in @($evt.tool_input.edits)) {
            $newText += [string]$e.new_string + "`n"
            $oldText += [string]$e.old_string + "`n"
        }
    }
    $newLines = @($newText -split "`r?`n")
    $oldLines = @($oldText -split "`r?`n")

    # The committed copy of the file, to tell genuinely new lines from lines that were already there.
    $headLines = @()
    $ErrorActionPreference = 'Continue'
    $dir = Split-Path -Parent $path
    $root = (& git -C $dir rev-parse --show-toplevel 2>$null)
    if ($root) {
        $rel = $path.Substring(([string]$root -replace '\\', '/').TrimEnd('/').Length + 1)
        $head = (& git -C $root show "HEAD:$rel" 2>$null)
        if ($LASTEXITCODE -eq 0 -and $head) { $headLines = @($head) }
    }
    $ErrorActionPreference = 'Stop'
    $known = @{}
    foreach ($l in ($oldLines + $headLines)) { $known[$l.Trim()] = $true }
    $added = @($newLines | Where-Object { $_.Trim() -ne '' -and -not $known.ContainsKey($_.Trim()) })
    # Code only: skip pure comment lines.
    $addedCode = @($added | Where-Object { $_.Trim() -notmatch '^(//|\*|/\*)' })

    $isPrinciples = $path -match '/Source/LivingLandscapes/Principles\.cs$'
    $isTest = $path -match '/Source/LivingLandscapes\.Tests/'
    $msgs = New-Object System.Collections.Generic.List[string]
    $file = Split-Path -Leaf $path

    # W1: existing line of Principles.cs changed or removed.
    if ($isPrinciples -and $tool -ne 'Write') {
        $newSet = @{}
        foreach ($l in $newLines) { $newSet[$l.Trim()] = $true }
        $gone = @($oldLines | Where-Object { $_.Trim() -ne '' -and $_.Trim() -notmatch '^(//|\*|/\*|\{|\})' -and -not $newSet.ContainsKey($_.Trim()) })
        if ($gone.Count -gt 0) {
            $msgs.Add("W1: you changed or removed $($gone.Count) existing line(s) of Principles.cs (the one file that holds the natural-law equations). Changing an existing equation or default there needs the owner's approval; if you do not have it quoted, stop and ask. Adding a new function is fine.")
        }
    }

    # W2: a test lost assertions or got a skip marker, against the committed copy.
    if ($isTest -and $headLines.Count -gt 0 -and $tool -ne 'Edit-none') {
        $current = if (Test-Path -LiteralPath $path) { @(Get-Content -LiteralPath $path) } else { @() }
        $pattern = '\bAssert\.|\bShould\(|\[Fact|\[Theory|\[InlineData|\bTestCase\('
        $before = @($headLines | Where-Object { $_ -match $pattern }).Count
        $after = @($current | Where-Object { $_ -match $pattern }).Count
        $skips = @($added | Where-Object { $_ -match 'Skip\s*=|\[Ignore|\[Explicit|Assert\.Skip' }).Count
        if ($after -lt $before -or $skips -gt 0) {
            $msgs.Add("W2: $file has fewer checks than the committed version ($before before, $after now) or gained a skip marker. A test or check is never weakened, deleted or loosened to make a change pass. If the test was wrong, say so and get the owner's word.")
        }
    }

    if (-not $isPrinciples -and -not $isTest) {
        # W3: a new numeric constant (a fixed threshold, cap or limit is a rule).
        $consts = @($addedCode | Where-Object {
            $_ -match '\b(const|static\s+readonly)\s+(float|double|int)\s+\w+\s*=\s*-?[0-9]' -and
            $_ -notmatch '=\s*-?(0|1|2|0\.5)(\.0+)?f?\s*;'
        })
        if ($consts.Count -gt 0) {
            $first = $consts[0].Trim()
            $msgs.Add("W3: new fixed number in ${file}: '$first'. A fixed threshold, cap, distance limit or per-map scale is a rule, not a law. It is allowed only with a GitHub issue that names it and the principle that will replace it, or with the owner's written authorization. If it is a law's own coefficient, take it from the equation in Principles.cs.")
        }
    }

    if (-not $isTest) {
        # W4: height, elevation or relief compared in double precision.
        $dbl = @($addedCode | Where-Object {
            $_ -match '(?i)(height|elevation|relief)' -and
            $_ -match '\bdouble\b|\(double\)|\bMath\.(Min|Max|Abs|Pow|Sqrt|Log|Exp)\(' -and
            $_ -match '[<>]=?|Math\.(Min|Max)\('
        })
        if ($dbl.Count -gt 0) {
            $first = $dbl[0].Trim()
            $msgs.Add("W4: a height, elevation or relief comparison in double precision in ${file}: '$first'. Terrain-core arithmetic that compares heights must use the single-precision ...Float functions and float throughout (issue 262: double changes maps chaotically). Ignore this if it is not terrain-core code.")
        }
    }

    if ($msgs.Count -gt 0) {
        $text = "Living Landscapes watchdog (warning only, nothing was blocked): " + ($msgs -join ' ') +
            " Run /architect-review before opening the pull request."
        $out = @{ hookSpecificOutput = @{ hookEventName = 'PostToolUse'; additionalContext = $text } }
        [Console]::Out.Write(($out | ConvertTo-Json -Depth 5 -Compress))
    }
}
catch {
    # A hook must never get in the way.
}
exit 0
