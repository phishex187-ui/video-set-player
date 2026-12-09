@echo off
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" ^
  /target:winexe /optimize+ /utf8output ^
  /out:VideoOverlay.exe ^
  /r:System.dll,System.Drawing.dll,System.Windows.Forms.dll ^
  VideoOverlay.cs AssemblyInfo.cs
