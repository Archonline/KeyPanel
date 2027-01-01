# Configure KeyPanel HTTP.sys URL permissions and Private-network firewall access.
$ErrorActionPreference = "Stop"
function Wait-And-Exit { param([string]$Message,[int]$Code=0); Write-Host ""; Write-Host $Message; Read-Host "Press Enter to close"; exit $Code }
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $powershell = (Get-Process -Id $PID).Path
        Start-Process -FilePath $powershell -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
        exit
    }

    $prefixes = @("http://+:8765/keypanel/", "http://+:18080/")
    foreach ($prefix in $prefixes) {
        $listing = (& netsh.exe http show urlacl 2>&1 | Out-String)
        if ($listing -match [regex]::Escape($prefix)) { continue }
        $output = (& netsh.exe http add urlacl "url=$prefix" "sddl=D:(A;;GX;;;BU)" 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) {
            $verify = (& netsh.exe http show urlacl 2>&1 | Out-String)
            if ($verify -notmatch [regex]::Escape($prefix)) { throw "Could not reserve $prefix. $output" }
        }
    }

    foreach ($port in @(8765, 18080)) {
        $ruleName = "KeyPanel Companion TCP $port"
        $rule = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
        if ($null -eq $rule) {
            New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort $port -Profile Private -RemoteAddress LocalSubnet | Out-Null
        } else {
            Set-NetFirewallRule -DisplayName $ruleName -Enabled True -Direction Inbound -Action Allow -Profile Private -RemoteAddress LocalSubnet | Out-Null
        }
    }
    Write-Host "SUCCESS: KeyPanel Web App (TCP 18080) and authenticated receiver (TCP 8765) are available to your Private LAN only." -ForegroundColor Green
    Write-Host "On your phone, open http://<PC-IPv4>:18080 and pair using ws://<PC-IPv4>:8765/keypanel/."
    Wait-And-Exit "Restart KeyPanel Companion."
} catch {
    Write-Host "SETUP FAILED:" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Wait-And-Exit "Please copy the error above and send it here." 1
}