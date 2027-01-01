# KeyPanel receiver setup
# Automatically configures HTTPS/WSS certificates, the companion receiver (8765), and bundled web host (8443).
# Only opens both TCP ports on Private network profiles.

$ErrorActionPreference = "Stop"

function Wait-And-Exit {
    param([string]$Message, [int]$Code = 0)
    Write-Host ""
    Write-Host $Message
    Write-Host ""
    Read-Host "Press Enter to close"
    exit $Code
}

function Ensure-UrlReservation {
    param([Parameter(Mandatory=$true)][string]$Prefix)

    # Enumerate all URLACL entries. Filtered netsh queries can miss an existing
    # reservation on some Windows versions even though add then returns Error 183.
    $listing = (& netsh.exe http show urlacl 2>&1 | Out-String)
    $found = $false
    foreach ($line in ($listing -split "`r?`n")) {
        if ($line -match '^\s*Reserved URL\s*:\s*(.*?)\s*$' -and
            [string]::Equals($Matches[1], $Prefix, [StringComparison]::OrdinalIgnoreCase)) {
            $found = $true
            break
        }
    }

    if ($found) {
        # Remove only this exact KeyPanel-owned URL prefix, not any broader ACL.
        $deleteOutput = (& netsh.exe http delete urlacl "url=$Prefix" 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) {
            throw "Could not refresh the existing KeyPanel URL reservation for $Prefix. $deleteOutput"
        }
    }

    $addOutput = (& netsh.exe http add urlacl "url=$Prefix" "sddl=D:(A;;GX;;;BU)" 2>&1 | Out-String)
    if ($LASTEXITCODE -ne 0) {
        # A parallel setup may have created it. Confirm by enumerating the full table.
        $afterAdd = (& netsh.exe http show urlacl 2>&1 | Out-String)
        $exists = $false
        foreach ($line in ($afterAdd -split "`r?`n")) {
            if ($line -match '^\s*Reserved URL\s*:\s*(.*?)\s*$' -and
                [string]::Equals($Matches[1], $Prefix, [StringComparison]::OrdinalIgnoreCase)) {
                $exists = $true
                break
            }
        }
        if (-not $exists) { throw "URL reservation add failed for $Prefix. $addOutput" }
    }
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

    $prefix = "https://+:8765/keypanel/"
    $webPrefix = "https://+:8443/"
    
    Write-Host "Configuring KeyPanel HTTPS listener permission..."
    Ensure-UrlReservation -Prefix $prefix

    Write-Host "Configuring KeyPanel HTTPS Web host permission..."
    Ensure-UrlReservation -Prefix $webPrefix


    Write-Host "Creating or refreshing the KeyPanel TLS certificate..."
    $addresses = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -ne "127.0.0.1" -and $_.AddressState -eq "Preferred" } | Select-Object -ExpandProperty IPAddress -Unique)
    $cert = New-SelfSignedCertificate -Subject "CN=$env:COMPUTERNAME" -DnsName @($env:COMPUTERNAME, "localhost") -CertStoreLocation "Cert:\\LocalMachine\\My" -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature, KeyEncipherment -NotAfter (Get-Date).AddYears(5)
    $root = Get-ChildItem Cert:\\LocalMachine\\Root | Where-Object Thumbprint -eq $cert.Thumbprint
    if (-not $root) { Export-Certificate -Cert $cert -FilePath "$env:TEMP\\KeyPanel-Companion.cer" -Force | Out-Null; Import-Certificate -FilePath "$env:TEMP\\KeyPanel-Companion.cer" -CertStoreLocation Cert:\\LocalMachine\\Root | Out-Null }
    foreach ($tlsPort in @(8765,8443)) {
        & netsh.exe http delete sslcert "ipport=0.0.0.0:$tlsPort" 2>$null | Out-Null
        & netsh.exe http add sslcert "ipport=0.0.0.0:$tlsPort" "certhash=$($cert.Thumbprint)" "appid={6A6D0C5B-5F48-4F31-9A1E-3A1F53B2D98A}" "certstorename=MY"
        if ($LASTEXITCODE -ne 0) { throw "Could not bind the TLS certificate to port $tlsPort." }
    }

    Write-Host "Configuring Private-network firewall access..."
    $ruleName = "KeyPanel Companion TCP 8765"
    $rule = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if ($null -eq $rule) {
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 -Profile Private | Out-Null
    } else {
        Set-NetFirewallRule -DisplayName $ruleName -Enabled True -Profile Private -Action Allow | Out-Null
    }
    $webRuleName = "KeyPanel Web Host TCP 8443"
    $webRule = Get-NetFirewallRule -DisplayName $webRuleName -ErrorAction SilentlyContinue
    if ($null -eq $webRule) {
        New-NetFirewallRule -DisplayName $webRuleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8443 -Profile Private | Out-Null
    } else {
        Set-NetFirewallRule -DisplayName $webRuleName -Enabled True -Profile Private -Action Allow | Out-Null
    }

    Write-Host ""
    Write-Host "SUCCESS: KeyPanel receiver permissions are configured." -ForegroundColor Green
    Write-Host "Now close and restart KeyPanel.Companion.exe."
    Write-Host "Make sure your Wi-Fi/Ethernet network is set to Private. The bundled web app is served over HTTPS on TCP 8443; control uses WSS on TCP 8765. The companion displays the correct SHA-256 certificate fingerprint in its Show pairing PIN dialog."
    Wait-And-Exit "Setup completed."
}
catch {
    Write-Host ""
    Write-Host "SETUP FAILED:" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host "If this is a managed/work PC, Windows policy may block firewall or HTTP listener changes."
    Wait-And-Exit "Please copy the error above and send it here." 1
}
