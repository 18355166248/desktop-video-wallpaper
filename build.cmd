@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "target=DesktopVideo.exe"
if not "%~1"=="" set "target=%~1"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /warnaserror+ /win32manifest:app.manifest /win32icon:Assets\Yinglan.ico /resource:Assets\Yinglan.png,Yinglan.png /out:"%target%" /r:System.Drawing.dll /r:System.Windows.Forms.dll Program.cs Background.cs WindowsDesktop.cs SystemWallpaper.cs SystemActions.cs Surface.cs PreviewPanel.cs DesktopLayer.cs VideoStream.cs Player.cs Library.cs Online.cs Acquisition.cs PanelForm.cs Gallery.cs HaoInbox.cs HaoVideos.cs HaoStage.cs PreviewFrames.cs Receiver.cs /r:System.Net.Http.dll /r:System.Web.Extensions.dll
set "result=%errorlevel%"
popd
exit /b %result%
