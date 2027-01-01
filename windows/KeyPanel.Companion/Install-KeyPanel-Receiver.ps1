# Optional KeyPanel legacy WebSocket receiver setup.
# Run once as Administrator only if the companion reports HTTP listener access denied.
# Configures the legacy ws:// receiver on TCP 8765; no TLS certificates or HTTPS ports.

$ErrorActionPreference = "Stop"

function Wait-And-Exit {
    param([string]$Message, [int]$Code = 0)
    Write-Host ""
    Write-Host $Message
    Write-Host ""
    Read-Host "Press Enter to close"
    exit $Code
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $powershell = (Get-Process -Id $PID).Path
        Start-Process -FilePath $powershell -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
        exit
    }

    $prefix = "http://+:8765/keypanel/"
    $listing = (& netsh.exe http show urlacl 2>&1 | Out-String)
    $exists = $false
    foreach ($line in ($listing -split "`r?`n")) {
        if ($line -match '^\s*Reserved URL\s*:\s*(.*?)\s*$' -and
            [string]::Equals($Matches[1], $prefix, [StringComparison]::OrdinalIgnoreCase)) {
            $exists = $true
            break
        }
    }

    if (-not $exists) {
        $addOutput = (& netsh.exe http add urlacl "url=$prefix" "sddl=D:(A;;GX;;;BU)" 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) {
            $verify = (& netsh.exe http show urlacl 2>&1 | Out-String)
            if ($verify -notmatch [regex]::Escape($prefix)) {
                throw "Could not reserve $prefix. $addOutput"
            }
        }
    }

    $ruleName = "KeyPanel Companion TCP 8765"
    $rule = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if ($null -eq $rule) {
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 -Profile Private | Out-Null
    } else {
        Set-NetFirewallRule -DisplayName $ruleName -Enabled True -Direction Inbound -Action Allow -Profile Private | Out-Null
    }

    Write-Host "SUCCESS: Legacy KeyPanel WebSocket receiver is configured." -ForegroundColor Green
    Write-Host "Restart KeyPanel Companion. Android connects to ws://<PC-IP>:8765/keypanel/ using the six-digit PIN."
    Write-Host "No TLS certificate or HTTPS reservation is required."
    Wait-And-Exit "Setup completed."
}
catch {
    Write-Host "SETUP FAILED:" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Wait-And-Exit "Please copy the error above and send it here." 1
}
