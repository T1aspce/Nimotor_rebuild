[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
function Retry([scriptblock]$Action) {
    for ($i = 0; $i -lt 40; $i++) {
        try { return (& $Action) } catch {
            if ($i -eq 39 -or $_.Exception.Message -notmatch '80010001|8001010A|拒绝|忙') { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}
$vs = New-Object -ComObject VisualStudio.DTE.18.0
try {
    Retry { $vs.SuppressUI = $true }
    Retry { $vs.Solution.Open((Join-Path (Split-Path $PSScriptRoot) 'NiMotor.sln')) }
    Start-Sleep -Seconds 3
    Write-Output $vs.Solution.FullName
    Write-Output $vs.Solution.Projects.Count
    $project = Retry { $vs.Solution.Projects.Item(1) }
    foreach ($name in 'ExperimentLogin.cs','Scope.cs','MainForm.cs') {
        $folder = if ($name -eq 'Scope.cs') { 'Controls' } else { 'Forms' }
        $item = Retry { $project.ProjectItems.Item($folder).ProjectItems.Item($name) }
        Write-Output $item.Name
        $window = Retry { $item.Open('{7651A702-06E5-11D1-8EBD-00A0C90F26EA}') }
        if ($null -eq $window) { throw 'No designer window returned' }
        Retry { $window.Activate() }
        Start-Sleep -Milliseconds 1500
        Retry { Write-Output $item.IsOpen('{7651A702-06E5-11D1-8EBD-00A0C90F26EA}') }

        Retry { $window.Close(2) }
    }
} finally {
    Retry { $vs.Quit() }
}
