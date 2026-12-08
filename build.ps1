# Compila Nutz Remote Control (x86) usando el compilador de C# incluido en Windows (.NET Framework 4.x).
# Uso:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out  = Join-Path $root 'dist'
$obj  = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $out, $obj | Out-Null

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "No se encontró csc.exe (.NET Framework 4.x) en $csc" }

# --- Generar icono .ico (PNG embebido) dibujando el logo ---
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $obj 'app.ico'
$logoSrc = @'
using System.Drawing; using System.Drawing.Drawing2D;
public static class LogoGen {
  static GraphicsPath RR(RectangleF r, float rad){ var p=new GraphicsPath(); float d=rad*2;
    p.AddArc(r.X,r.Y,d,d,180,90); p.AddArc(r.Right-d,r.Y,d,d,270,90); p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.X,r.Bottom-d,d,d,90,90); p.CloseFigure(); return p; }
  public static Bitmap Make(int size){
    var bmp=new Bitmap(size,size); using(var g=Graphics.FromImage(bmp)){ g.SmoothingMode=SmoothingMode.AntiAlias;
    using(var path=RR(new RectangleF(0,0,size-1,size-1),size*0.22f)) using(var bg=new LinearGradientBrush(new PointF(0,0),new PointF(size,size),Color.FromArgb(255,255,153,51),Color.FromArgb(255,214,72,34))) g.FillPath(bg,path);
    float w=size*0.36f,h=size*0.7f,x=(size-w)/2,y=size*0.15f;
    using(var p=RR(new RectangleF(x,y,w,h),w*0.3f)) using(var b=new SolidBrush(Color.FromArgb(255,30,32,38))) g.FillPath(b,p);
    using(var b=new SolidBrush(Color.FromArgb(255,255,153,51))){ float d=w*0.42f; g.FillEllipse(b,x+(w-d)/2,y+h*0.12f,d,d); }
    using(var b=new SolidBrush(Color.FromArgb(230,255,255,255))){ float d=w*0.16f; for(int r=0;r<3;r++) for(int c=0;c<2;c++) g.FillEllipse(b,x+w*(0.27f+c*0.3f)-d/2,y+h*(0.5f+r*0.13f),d,d); } }
    return bmp; } }
'@
if (-not ('LogoGen' -as [type])) { Add-Type -TypeDefinition $logoSrc -ReferencedAssemblies System.Drawing }
$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $bmp = [LogoGen]::Make($s); $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); ,$ms.ToArray()
}
$fs = [IO.File]::Create($ico); $bw = New-Object IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()

# --- Compilar ---
$exe = Join-Path $out 'NutzRemoteControl.exe'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x86', '/optimize+', '/codepage:65001',
    "/out:$exe", "/win32icon:$ico",
    "/resource:$(Join-Path $root 'web\index.html'),index.html",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll'
) + $src
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "La compilación falló" }
Write-Host "`nListo: $exe" -ForegroundColor Green
