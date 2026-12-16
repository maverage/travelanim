$ErrorActionPreference='Stop'
# Run in a fresh PowerShell 7 process from the repository root.
# Uses the real encoder class. Requires ffmpeg and ffprobe on PATH.
New-Item -ItemType Directory -Force Temp | Out-Null
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
foreach($file in Get-ChildItem Assets/TravelAnim -Recurse -Filter *.cs){
 $errors=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName)).GetDiagnostics() | Where-Object Severity -eq Error
 if ($errors){throw "$file $errors"}
}
'Roslyn syntax OK'
$src=Get-Content -Raw Assets/TravelAnim/Scripts/Export/FfmpegPipe.cs
$src+="
"+(Get-Content -Raw Assets/TravelAnim/Scripts/Core/TravelTypes.cs)
$src+=@'
namespace TravelAnim {
 public static class TestPipe {
  public static void Run(string dir) {
   var exe=FfmpegPipe.Find(dir);
   foreach(var fmt in new[]{VideoFormat.MP4_H264,VideoFormat.MP4_H265,VideoFormat.MOV_ProRes}){
    var path=dir+"/"+fmt+(fmt==VideoFormat.MOV_ProRes?".mov":".mp4");
    using(var pipe=new FfmpegPipe(exe,path,fmt,128,72,12,12,16,dir+"/tone.wav")){
     var b=new byte[128*72*4];
     for(int f=0;f<12;f++){
      for(int p=0;p<128*72;p++){
       b[4*p+(p<128*36?2:0)]=240;
       b[4*p+1]=(byte)(f*18);
       b[4*p+3]=255;
      }
      pipe.Write(b);
     }
     pipe.Finish();
    }
   }
  }
 }
}
'@
Add-Type -TypeDefinition $src
$dir=New-Item -ItemType Directory -Path "Temp/pipe test $([guid]::NewGuid())"
ffmpeg -v error -f lavfi -i sine=duration=0.25 "$dir/tone.wav"
[TravelAnim.TestPipe]::Run($dir.FullName)
$clips = @(Get-ChildItem $dir -File | Where-Object Extension -in '.mp4','.mov')
if ($clips.Count -ne 3) { throw 'Expected three files' }
foreach ($clip in $clips) {
    $clip.FullName
    $info = ffprobe -v error -show_entries stream=codec_name,nb_frames,duration -of json $clip.FullName | ConvertFrom-Json
    if ($info.streams.Count -ne 2 -or $info.streams[0].nb_frames -ne 12) { throw 'Missing frames or audio' }
    foreach ($stream in $info.streams) {
        if ([Math]::Abs([double]$stream.duration - 1) -gt .001) { throw 'Bad duration' }
    }
    $raw = $clip.FullName + '.raw'
    ffmpeg -v error -i $clip.FullName -f rawvideo -pix_fmt rgb24 $raw
    $b = [IO.File]::ReadAllBytes($raw)
    for ($i = 0; $i -lt 12; $i++) {
        $offset = 128*72*3*$i
        if ($b[$offset] -lt 180 -or $b[$offset+128*65*3+2] -lt 180 -or
            [Math]::Abs($b[$offset+1] - $i*18) -gt 12) { throw "Bad orientation/order at frame $i" }
    }
}
'Orientation/order OK'
