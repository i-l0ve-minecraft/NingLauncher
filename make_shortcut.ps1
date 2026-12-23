param(
    [string]$Target,
    [string]$WorkDir
)
$desktop = [Environment]::GetFolderPath('Desktop')
$s = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $desktop 'NingLauncher.lnk'))
$s.TargetPath = $Target
$s.WorkingDirectory = $WorkDir
$s.IconLocation = $Target + ',0'
$s.Description = 'NingLauncher'
$s.Save()
