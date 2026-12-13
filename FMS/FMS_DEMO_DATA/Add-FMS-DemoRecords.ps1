[CmdletBinding()]
param(
    [string] $Server = '(localdb)\MSSQLLocalDB',
    [string] $Database = 'FMS_DB',
    [switch] $Preview
)

$ErrorActionPreference = 'Stop'
if ($Server -notmatch '^\(localdb\)\\[\w.-]+$') {
    throw 'Choose a LocalDB instance for this demo import.'
}

$sqlFile = Join-Path $PSScriptRoot 'Add_FMS_Demo_Records.sql'
$sqlcmd = Get-Command sqlcmd -CommandType Application -ErrorAction Stop

if (-not $Preview) {
    $projectDirectory = Split-Path -Parent $PSScriptRoot
    $privateDirectory = Join-Path $projectDirectory 'App_Data\PrivateFiles'
    [void] [System.IO.Directory]::CreateDirectory($privateDirectory)

    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        foreach ($number in 1..30) {
            foreach ($kind in 'profile', 'brief', 'proposal', 'reference', 'delivery') {
                $bytes = [System.Text.Encoding]::ASCII.GetBytes("FMS demo project $number - $kind.")
                $storageName = [BitConverter]::ToString($sha256.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant()
                $filePath = Join-Path $privateDirectory $storageName
                if (Test-Path -LiteralPath $filePath) {
                    $actual = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash
                    if ($actual -ne $storageName) {
                        throw "The demo attachment already exists with different contents: $storageName"
                    }
                } else {
                    [System.IO.File]::WriteAllBytes($filePath, $bytes)
                }
            }
        }
    } finally {
        $sha256.Dispose()
    }
}

$commit = [int] (-not $Preview)
& $sqlcmd.Source -S $Server -E -b -d $Database -W -s '|' -i $sqlFile -v "Commit=$commit"
if ($LASTEXITCODE -ne 0) {
    throw "FMS demo import failed with sqlcmd exit code $LASTEXITCODE."
}
