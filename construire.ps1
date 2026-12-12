# Construit "Fenêtres texturées.exe" avec le compilateur C# du SDK .NET déjà installé.
# Le programme vise .NET Framework 4.8 (présent dans Windows 10 et 11) : un seul .exe, rien à installer.
param([switch]$SansEssais)
$ErrorActionPreference = 'Stop'
$ici = $PSScriptRoot

$sdk = Get-ChildItem "$env:ProgramFiles\dotnet\sdk" -Directory | Where-Object { Test-Path "$($_.FullName)\Roslyn\bincore\csc.dll" } |
    Sort-Object { [version]($_.Name -replace '-.*$', '') } | Select-Object -Last 1
if (-not $sdk) { throw 'SDK .NET introuvable (dotnet\sdk\*\Roslyn\bincore\csc.dll).' }
$csc = "$($sdk.FullName)\Roslyn\bincore\csc.dll"
$ref = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if (-not (Test-Path "$ref\mscorlib.dll")) { throw "Assemblys de référence .NET 4.8 introuvables ($ref)." }

# --- icône : une fenêtre avec une guirlande, de la neige et un cœur en pixels
$ico = Join-Path $ici 'src\icone.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $images = @()
    foreach ($t in 16, 24, 32, 48, 64, 256) {
        $b = New-Object Drawing.Bitmap $t, $t
        $g = [Drawing.Graphics]::FromImage($b)
        $g.SmoothingMode = 'AntiAlias'
        $f = $t / 64.0
        function Dessiner-Rect($x, $y, $l, $h, $c) { $g.FillRectangle((New-Object Drawing.SolidBrush $c), [single]($x * $f), [single]($y * $f), [single]($l * $f), [single]($h * $f)) }
        function Dessiner-Rond($x, $y, $r, $c) { $g.FillEllipse((New-Object Drawing.SolidBrush $c), [single](($x - $r) * $f), [single](($y - $r) * $f), [single](2 * $r * $f), [single](2 * $r * $f)) }
        Dessiner-Rect 4 8 56 50 ([Drawing.Color]::FromArgb(255, 20, 22, 30))
        Dessiner-Rect 4 8 56 11 ([Drawing.Color]::FromArgb(255, 44, 120, 200))
        Dessiner-Rect 6 21 52 35 ([Drawing.Color]::FromArgb(255, 34, 40, 56))
        foreach ($i in 0..4) { Dessiner-Rond (10 + $i * 11) 20 3.2 ([Drawing.Color]::FromArgb(255, @(230, 60, 60, 255, 90)[$i], @(60, 200, 90, 210, 200)[$i], @(60, 80, 230, 60, 255)[$i])) }
        foreach ($p in @(@(14, 34), @(26, 44), @(46, 30), @(38, 50), @(52, 44))) { Dessiner-Rond $p[0] $p[1] 2.2 ([Drawing.Color]::White) }
        $rouge = [Drawing.Color]::FromArgb(255, 235, 50, 80)
        foreach ($c in @(@(26, 30, 4, 4), @(34, 30, 4, 4), @(24, 34, 16, 4), @(26, 38, 12, 4), @(28, 42, 8, 3), @(30, 45, 4, 3))) { Dessiner-Rect $c[0] $c[1] $c[2] $c[3] $rouge }
        $g.Dispose()
        $m = New-Object IO.MemoryStream
        $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
        $images += , @($t, $m.ToArray())
        $b.Dispose()
    }
    $o = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $o
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
    $pos = 6 + 16 * $images.Count
    foreach ($i in $images) {
        $c = [byte]($(if ($i[0] -ge 256) { 0 } else { $i[0] }))
        $w.Write($c); $w.Write($c); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i[1].Length); $w.Write([uint32]$pos)
        $pos += $i[1].Length
    }
    foreach ($i in $images) { $w.Write([byte[]]$i[1]) }
    [IO.File]::WriteAllBytes($ico, $o.ToArray())
}

$noms = 'mscorlib', 'System', 'System.Core', 'System.Xml', 'WindowsBase', 'PresentationCore', 'PresentationFramework',
    'System.Xaml', 'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Drawing', 'System.Windows.Forms',
    'System.Management', 'System.Web.Extensions', 'Microsoft.CSharp'
$refs = $noms | ForEach-Object { "-r:$ref\$_.dll" }
$commun = @('-nologo', '-noconfig', '-nostdlib+', '-langversion:latest', '-optimize+', '-unsafe+', '-warn:4', '-nowarn:1701,1702', '-platform:anycpu', '-utf8output', '-codepage:65001')
$moteur = 'Natif', 'Outils', 'Packs', 'Traitement', 'Retexture', 'Capture', 'Applis', 'Habillage', 'Moteur' | ForEach-Object { "$ici\src\$_.cs" }
# moteur des jeux (ancienne appli « Packs de textures ») : remplace des fichiers d'images (Among Us, Minecraft, Roblox...)
$jeux = 'Outils', 'Images', 'Dds', 'Packs', 'Cibles', 'CiblesJeux' | ForEach-Object { "$ici\src\jeux\$_.cs" }

if (-not $SansEssais -and (Test-Path "$ici\tests\Essais.cs")) {
    New-Item -ItemType Directory -Force "$ici\essais" | Out-Null
    & dotnet $csc @commun -target:exe "-out:$ici\essais\Essais.exe" @refs @moteur "$ici\tests\Essais.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Les essais ne compilent pas.' }
}
if (-not $SansEssais) {
    New-Item -ItemType Directory -Force "$ici\essais" | Out-Null
    & dotnet $csc @commun -target:exe "-out:$ici\essais\EssaisJeux.exe" @refs @jeux "$ici\tests\EssaisJeux.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Les essais des jeux ne compilent pas.' }
}

$sortie = "$ici\Fenêtres texturées.exe"
New-Item -ItemType Directory -Force "$ici\obj" | Out-Null
$neuf = "$ici\obj\Fenêtres texturées.exe"
& dotnet $csc @commun -target:winexe "-out:$neuf" "-win32icon:$ico" "-win32manifest:$ici\src\app.manifest" `
    "-resource:$ici\src\Fenetre.xaml,Fenetre.xaml" "-resource:$ico,icone.ico" `
    @refs @moteur @jeux "$ici\src\Fenetre.cs" "$ici\src\FenetreJeux.cs" "$ici\src\Programme.cs"
if ($LASTEXITCODE -ne 0) { throw 'La fenêtre ne compile pas.' }
Get-ChildItem "$ici\*.ancien" -ErrorAction SilentlyContinue | Remove-Item -ErrorAction SilentlyContinue
if (Test-Path $sortie) {
    try { Remove-Item $sortie -ErrorAction Stop }
    catch {
        # l'appli est ouverte : Windows laisse renommer un .exe en marche, la prochaine ouverture prendra le nouveau
        Move-Item $sortie "$ici\Fenêtres texturées $(Get-Date -Format 'HHmmss').ancien"
        Write-Host "L'appli est ouverte : la nouvelle version servira à sa prochaine ouverture."
    }
}
Move-Item $neuf $sortie
Write-Host "OK : $sortie"
