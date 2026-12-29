# Rebuild with Windows PowerShell, Blender 5.3 and the pack's own BZP1 mesh.
# All scene elements here are original work. No game files are required.
# Cycles renders to transparent sRGB, then GDI+ downsamples for Unity's UI.
[CmdletBinding()]
param(
    [string] $Blender = "$env:ProgramFiles\Blender Foundation\Blender 5.3\blender.exe",
    [string] $Scratch = (Join-Path $env:TEMP 'CodexTaskScratch\BelowZeroIcons'),
    [string] $Root
)
$ErrorActionPreference='Stop'
[void][System.IO.Directory]::CreateDirectory($Scratch)
if (!$Root) { $Root = Split-Path -Parent $PSScriptRoot }
$source=Join-Path $PSScriptRoot 'Icons\build.py'
$mesh=Join-Path $Root 'src\Pistol\TechPistol.mesh'
$output=Join-Path $Root 'src\Icons'
$preview=Join-Path $PSScriptRoot 'Icons\Preview.png'
$names=@('SeatruckDrive1','SeatruckDrive2','SeatruckRegulator','PrawnJets2','PrawnStride',
          'AutoSorter','SortTarget','StandingSorter','StandingTarget','DockUnloader','TechPistol')
& $Blender -b --factory-startup --threads 13 --python-exit-code 1 --python $source -- $Scratch $mesh
if ($LASTEXITCODE) { throw 'Blender failed to render the item set.' }
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class InventoryRenders {
    // A restrained low-side contact shadow keeps dark diving gear readable
    // against the familiar blue UI while the whole outer margin stays clear.
    static void Contact(Bitmap image) {
        var alpha=new int[128,128];
        for(int y=0;y<128;y++) for(int x=0;x<128;x++) {
            alpha[x,y]=image.GetPixel(x,y).A;
        }
        for(int y=3;y<126;y++) for(int x=2;x<126;x++) {
            Color pixel=image.GetPixel(x,y);
            if(pixel.A==255) continue;
            double near=0,far=0;
            for(int j=-1;j<=1;j++) for(int i=-1;i<=1;i++) {
                near+=alpha[x+i,y-1+j]*(2-Math.Abs(i))*(2-Math.Abs(j));
                far+=alpha[x+i-1,y-2+j]*(2-Math.Abs(i))*(2-Math.Abs(j));
            }
            double opacity=(near*.58+far*.22)/16;
            double a=pixel.A+opacity*(1-pixel.A/255.0);
            if(a<1)continue;
            double r=pixel.A/a;
            image.SetPixel(x,y,Color.FromArgb((int)Math.Round(a),(int)Math.Round(r*pixel.R),
                (int)Math.Round(r*pixel.G+3*(1-r)),(int)Math.Round(r*pixel.B+12*(1-r))));
        }
    }

    public static void Build(string dir, string output, string preview, string[] names) {
        Directory.CreateDirectory(output);
        using(var sheet=new Bitmap(5*150,3*145,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(sheet)) {
            g.Clear(Color.FromArgb(21,54,85));
            for(int i=0;i<names.Length;i++) {
                string name="BZ"+names[i]+".png";
                using(var hi=new Bitmap(Path.Combine(dir,name)))
                using(var dst=new Bitmap(128,128,PixelFormat.Format32bppArgb)) {
                    if(hi.Width!=384 || hi.Height!=384)throw new InvalidDataException(name);
                    using(var target=Graphics.FromImage(dst)) {
                        target.PixelOffsetMode=PixelOffsetMode.HighQuality;
                        target.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        using(var attr=new ImageAttributes()) {
                            attr.SetWrapMode(WrapMode.TileFlipXY);
                            target.DrawImage(hi,new Rectangle(0,0,128,128),0,0,hi.Width,hi.Height,GraphicsUnit.Pixel,attr);
                        }
                    }
                    var path=Path.Combine(output,name);
                    Contact(dst);
                    dst.Save(path,ImageFormat.Png);
                    if(new FileInfo(path).Length>=65536)throw new InvalidDataException(name);
                    using(var imported=new Bitmap(path)) {
                        if(imported.Width!=128 || imported.Height!=128 || imported.PixelFormat!=PixelFormat.Format32bppArgb ||
                            imported.GetPixel(0,0).A!=0 || imported.GetPixel(127,127).A!=0)
                            throw new InvalidDataException(name);
                        g.DrawImageUnscaled(imported,11+150*(i%5),8+145*(i/5));
                        if(i<10)g.DrawImage(imported,184+56*i,338,52,52);
                    }
                }
            }
            sheet.Save(preview,ImageFormat.Png);
        }
    }
}
'@
[InventoryRenders]::Build($Scratch,$output,$preview,$names)
