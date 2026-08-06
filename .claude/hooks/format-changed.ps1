# Formats the file a Write/Edit just touched: CSharpier for .cs, Prettier for web assets.
# Reads the hook payload from stdin; a hook must never fail the tool call, so every
# path exits 0.

$ErrorActionPreference = 'Continue'

try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $path = $payload.tool_input.file_path
}
catch {
    exit 0  # unrecognised payload shape - nothing to format, not an error
}

if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path $path)) { exit 0 }

$extension = [System.IO.Path]::GetExtension($path).ToLowerInvariant()

switch ($extension) {
    '.cs' {
        # Snippets under docs/ are illustrative fragments, not compilable files -
        # CSharpier fails on them and the noise is worse than the inconsistency.
        if ($path -match '[\\/]docs[\\/]snippets[\\/]') { exit 0 }
        dotnet csharpier format $path 2>&1 | Out-Null
    }
    # No '.md' here: markdown is outside Prettier's remit. See docs/coding-standards.md, Formatting.
    { $_ -in '.html', '.css', '.js', '.jsx', '.ts', '.tsx', '.json' } {
        if (Test-Path 'node_modules/.bin/prettier') {
            npx --no-install prettier --write $path 2>&1 | Out-Null
        }
    }
}

exit 0
