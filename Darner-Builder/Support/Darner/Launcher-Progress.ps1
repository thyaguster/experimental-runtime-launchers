function Write-LauncherSignal([string]$Kind,[string]$State,[string]$Message,[string]$Latest='',[string]$Installed='') {
    $value=[ordered]@{kind=$Kind;state=$State;message=$Message;latest=$Latest;installed=$Installed}
    Write-Output ('@@DARNER@@'+($value | ConvertTo-Json -Compress))
}
