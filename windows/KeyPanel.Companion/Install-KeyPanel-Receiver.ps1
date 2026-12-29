# KeyPanel receiver setup
# Run this script once as Administrator. It grants standard local users permission
# to listen on the KeyPanel URL and allows inbound TCP 8765 on Private networks only.
# The six-digit PIN remains required by the application before commands are accepted.

$ErrorActionPreference = "Stop"
$prefix = "http://+:8765/keypanel/"
$sid = "*S-1-5-32-545" # BUILTIN\Users

Write-Host "Configuring KeyPanel HTTP listener permission..."
$urlAcl = (& netsh http show urlacl url=$prefix 2>&1 | Out-String)
if ($LASTEXITCODE -ne 0 -or $urlAcl -notmatch [regex]::Escape($prefix)) {
    & netsh http add urlacl url=$prefix user=$sid
    if ($LASTEXITCODE -ne 0) { throw "Could not reserve $prefix. $urlAcl" }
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
Write-Host "KeyPanel receiver setup completed."
Write-Host "Close and restart KeyPanel.Companion.exe. Keep your network profile set to Private."
Read-Host "Press Enter to close"
