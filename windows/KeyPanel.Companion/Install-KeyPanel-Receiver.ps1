# KeyPanel receiver setup
# Automatically requests administrator permission and keeps the window open
# so errors can be read. Only opens TCP 8765 on Private network profiles.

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
    $isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

    if (-not $isAdmin) {
        Write-Host "Requesting administrator permission..."
        $powershell = (Get-Process -Id $PID).Path
        $args = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
        Start-Process -FilePath $powershell -ArgumentList $args -Verb RunAs
        exit
    }

    $prefix = "http://+:8765/keypanel/"
    $sid = "*S-1-5-32-545" # BUILTIN\Users

    Write-Host "Configuring KeyPanel HTTP listener permission..."
    $urlAcl = (& netsh.exe http show urlacl "url=$prefix" 2>&1 | Out-String)
    if ($LASTEXITCODE -ne 0 -or $urlAcl -notmatch [regex]::Escape($prefix)) {
        & netsh.exe http add urlacl "url=$prefix" "user=$sid"
        if ($LASTEXITCODE -ne 0) {
            throw "Could not reserve $prefix. netsh returned exit code $LASTEXITCODE."
        }
    } else {
        Write-Host "URL reservation already exists."
    }

    Write-Host "Configuring Private-network firewall access..."
    $ruleName = "KeyPanel Companion TCP 8765"
    $rule = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if ($null -eq $rule) {
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 -Profile Private | Out-Null
    } else {
        Set-NetFirewallRule -DisplayName $ruleName -Enabled True -Profile Private -Action Allow | Out-Null
    }

    Write-Host ""
    Write-Host "SUCCESS: KeyPanel receiver permissions are configured." -ForegroundColor Green
    Write-Host "Now close and restart KeyPanel.Companion.exe."
    Write-Host "Make sure your Wi-Fi/Ethernet network is set to Private."
    Wait-And-Exit "Setup completed."
}
catch {
    Write-Host ""
    Write-Host "SETUP FAILED:" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host "If this is a managed/work PC, Windows policy may block firewall or HTTP listener changes."
    Wait-And-Exit "Please copy the error above and send it here." 1
}
