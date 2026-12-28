# Mega Man: Rush Marine installer, Windows PowerShell 5.1, ASCII only.
#
# Asks for the player's own copy of the game (the folder of its 1.0.7 BREW build holding mmassault.mod and
# mmassaultqcif.bar), fetches the free General MIDI sound bank its music is played on (GeneralUser GS 2.0.3, pinned by
# its SHA-256, as scripts/fetch-soundbank.sh does), makes the game's pack with this part's own extractor (extract\, the
# one scripts/extract.sh and megaman-engine's cli extract run, published beside the app), and adds a Start menu
# shortcut. Then it is done: the app (mme-classic-brew.exe) only plays. Nothing is written into the game's folder, and
# nothing of the game is in this download.
#
#   install.cmd                       (double-click), or
#   powershell -ExecutionPolicy Bypass -File install.ps1 [-Game <the game's folder>] [-UserFolder <folder>]
#
#   -Game        the folder holding mmassault.mod and mmassaultqcif.bar; without it a folder dialog asks.
#   -UserFolder  the app's user folder; default %APPDATA%\mme-classic-brew (its project.godot's custom_user_dir_name).
#
# Written to the user folder: packs\rushmarine\ (the pack, made aside and swapped in by the extractor),
# logs\install-<stamp>.log. Downloaded to %LOCALAPPDATA%\mme-classic-brew\downloads\: GeneralUser-GS.sf2 and its
# LICENSE.txt, kept for the next run. Without the sound bank (no network) the pack is made all the same and the game
# plays without music; running the installer again later adds it.
[CmdletBinding()]
param(
    [string]$Game = '',
    [string]$UserFolder = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# the sound bank scripts/fetch-soundbank.sh pins (the extractor checks the same size and SHA-256 again)
$BankRepo = 'mrbumpy409/GeneralUser-GS'
$BankPin = '684543d5e5efaef08d02be50dcda8d552478fa60'
$BankFile = 'GeneralUser-GS.sf2'
$BankSize = 32319396
$BankSha256 = '9575028c7a1f589f5770fccc8cff2734566af40cd26ed836944e9a5152688cfe'
$BankUrl = "https://raw.githubusercontent.com/$BankRepo/$BankPin/$BankFile"
$LicenseUrl = "https://raw.githubusercontent.com/$BankRepo/$BankPin/documentation/LICENSE.txt"

$GameId = 'rushmarine'
$Wanted = @('mmassault.mod', 'mmassaultqcif.bar')
$Total = 4
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $UserFolder) { $UserFolder = Join-Path $env:APPDATA 'mme-classic-brew' }
$UserFolder = [IO.Path]::GetFullPath($UserFolder)
$LogDir = Join-Path $UserFolder 'logs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogFile = Join-Path $LogDir "install-$Stamp.log"

function Log([string]$Text) {
    $line = '{0} {1}' -f (Get-Date -Format 'HH:mm:ss'), $Text
    Write-Host $line
    Add-Content -LiteralPath $LogFile -Value $line -Encoding ASCII
}
function Step([int]$N, [string]$Text) { Log "==> [$N/$Total] $Text" }
function Fail([string]$Text) { throw $Text }
function Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLower() }
function Is-Game([string]$Folder) {
    if (-not $Folder) { return $false }
    foreach ($f in $Wanted) { if (-not (Test-Path -LiteralPath (Join-Path $Folder $f) -PathType Leaf)) { return $false } }
    return $true
}
# a download into $Target through a .part beside it, kept only when its size and SHA-256 are the pinned ones
function Get-Pinned([string]$Url, [string]$Target, [long]$Size, [string]$Sha) {
    $part = "$Target.part"
    if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part -Force }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    (New-Object Net.WebClient).DownloadFile($Url, $part)
    $gotSize = (Get-Item -LiteralPath $part).Length
    $gotSha = Sha256 $part
    if ($gotSize -ne $Size -or $gotSha -ne $Sha) {
        Remove-Item -LiteralPath $part -Force
        Fail "the download is $gotSize bytes with SHA-256 $gotSha, not the pinned $Size bytes and ${Sha}: nothing was kept"
    }
    Move-Item -LiteralPath $part -Destination $Target -Force
}

try {
    Log "Mega Man: Rush Marine installer; log $LogFile"
    Log "user folder $UserFolder"
    $App = Join-Path $PSScriptRoot 'mme-classic-brew.exe'
    $Extractor = Join-Path $PSScriptRoot 'extract\Extract.ClassicBrew.Run.exe'
    foreach ($p in @($App, $Extractor)) {
        if (-not (Test-Path -LiteralPath $p)) { Fail "$p is missing: the download is incomplete, unzip the whole folder it came in and run install.cmd from there" }
    }

    # ---- 1. the game's files ----
    Step 1 "locating your copy of the game"
    if (-not $Game) {
        Add-Type -AssemblyName System.Windows.Forms
        while ($true) {
            $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
            $dialog.Description = 'Pick the folder of your Mega Man: Rush Marine 1.0.7 (BREW): the one that holds mmassault.mod and mmassaultqcif.bar.'
            $dialog.ShowNewFolderButton = $false
            if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { Fail 'no folder picked: run the installer again, or pass -Game <folder>' }
            if (Is-Game $dialog.SelectedPath) { $Game = $dialog.SelectedPath; break }
            [void][System.Windows.Forms.MessageBox]::Show("$($dialog.SelectedPath) holds no mmassault.mod and mmassaultqcif.bar. Pick the folder that holds both (in a copy of 1.0.7, often a numbered folder inside it).", 'Mega Man: Rush Marine')
        }
    }
    $Game = [IO.Path]::GetFullPath($Game).TrimEnd('\')
    if (-not (Is-Game $Game)) { Fail "$Game holds no mmassault.mod and mmassaultqcif.bar: pass the folder that holds both" }
    foreach ($f in $Wanted) { Log ('{0}: {1} bytes' -f $f, (Get-Item -LiteralPath (Join-Path $Game $f)).Length) }

    # ---- 2. the sound bank ----
    Step 2 "the music's sound bank, GeneralUser GS 2.0.3 ($([math]::Round($BankSize / 1MB)) MB)"
    $Downloads = Join-Path $env:LOCALAPPDATA 'mme-classic-brew\downloads'
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    $Bank = Join-Path $Downloads $BankFile
    if ((Test-Path -LiteralPath $Bank) -and ((Get-Item -LiteralPath $Bank).Length -eq $BankSize) -and ((Sha256 $Bank) -eq $BankSha256)) {
        Log "already there: $Bank"
    } else {
        Log "downloading $BankFile from github.com/$BankRepo"
        try {
            Get-Pinned $BankUrl $Bank $BankSize $BankSha256
            Log "sha256 ok: $Bank"
        } catch {
            Log "WARNING: the sound bank could not be fetched ($($_.Exception.Message))."
            Log 'WARNING: the game is installed all the same and plays WITHOUT MUSIC. Run install.cmd again once you are online to add it.'
            $Bank = $null
        }
    }
    if ($Bank) {
        try { (New-Object Net.WebClient).DownloadFile($LicenseUrl, (Join-Path $Downloads 'LICENSE.txt')); Log "its licence: $(Join-Path $Downloads 'LICENSE.txt')" }
        catch { Log "note: the sound bank's licence text was not fetched; it is at github.com/$BankRepo, documentation/LICENSE.txt" }
    }

    # ---- 3. the pack ----
    Step 3 "the game's pack"
    $Packs = Join-Path $UserFolder 'packs'
    New-Item -ItemType Directory -Force -Path $Packs | Out-Null
    $arguments = @($GameId, '--from', $Game, '--to', $Packs)
    if ($Bank) { $arguments += @('--soundbank', $Bank) }
    $quoted = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $out = Join-Path $LogDir "install-$Stamp.extract.out.txt"
    $err = Join-Path $LogDir "install-$Stamp.extract.err.txt"
    Log "Extract.ClassicBrew.Run $quoted"
    $p = Start-Process -FilePath $Extractor -ArgumentList $quoted -NoNewWindow -Wait -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
    $text = ((Get-Content -LiteralPath $out -Raw -ErrorAction SilentlyContinue), (Get-Content -LiteralPath $err -Raw -ErrorAction SilentlyContinue)) -join "`n"
    Add-Content -LiteralPath $LogFile -Value $text -Encoding ASCII
    if ($p.ExitCode -ne 0) {
        $tail = ($text -split "`r?`n" | Where-Object { $_ } | Select-Object -Last 15) -join "`n"
        Fail "the extractor refused your files (exit $($p.ExitCode)):`n$tail"
    }
    $Manifest = Join-Path $Packs "$GameId\manifest.json"
    if (-not (Test-Path -LiteralPath $Manifest)) { Fail "the extractor exited 0 but wrote no $Manifest" }
    Log "pack: $(Join-Path $Packs $GameId)"

    # ---- 4. the shortcut ----
    Step 4 'the Start menu shortcut'
    $lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Mega Man Rush Marine.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $sc = $shell.CreateShortcut($lnk)
    $sc.TargetPath = $App
    $sc.WorkingDirectory = Split-Path -Parent $App
    $sc.Description = 'Mega Man: Rush Marine'
    $sc.Save()
    Log "Start menu shortcut: $lnk -> $App"

    Log ''
    if ($Bank) { Log 'Done. Mega Man: Rush Marine is installed, with its music.' }
    else { Log 'Done. Mega Man: Rush Marine is installed, WITHOUT MUSIC (the sound bank could not be fetched; run install.cmd again online to add it).' }
    Log "Start it from the Start menu: Mega Man Rush Marine ($App). Your game's folder $Game was only read."
    exit 0
} catch {
    Log "FAILED: $($_.Exception.Message)"
    Log "log: $LogFile"
    exit 1
}
