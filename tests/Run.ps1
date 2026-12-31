param([switch]$Online, [switch]$HaoPreview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$case = Join-Path ([IO.Path]::GetTempPath()) ('WallpaperTests-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $case
Push-Location -LiteralPath $case
try {
    $source = Get-ChildItem -LiteralPath $root,$PSScriptRoot -File -Filter '*.cs'
    & $compiler /nologo /warn:4 /warnaserror+ /platform:x64 /optimize+ /main:Integration /out:Tests.exe "/win32manifest:$root\app.manifest" "/win32icon:$root\Assets\Yinglan.ico" "/resource:$root\Assets\Yinglan.png,Yinglan.png" /r:System.Management.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll $source.FullName
    if ($LASTEXITCODE) { throw 'Test build failed' }
    ffmpeg -v error -nostdin -filter_threads 1 -f lavfi -i 'color=0x16477e:size=1920x1080:duration=1' -frames:v 1 -threads 1 '蓝色 样本.png'
    if ($LASTEXITCODE) { throw 'Cannot prepare image' }
    ffmpeg -v error -nostdin -filter_threads 1 -f lavfi -i 'color=0x31465b:size=1920x1080:rate=24:duration=2' -f lavfi -i 'sine=frequency=400:duration=2' -vf "drawbox=x=0:y=0:w=iw:h=ih:color=0x654032:t=fill:enable='gte(t,1)'" -threads 2 -c:v libx264 -preset ultrafast -c:a aac demo.mp4
    if ($LASTEXITCODE) { throw 'Cannot prepare video' }
    ffmpeg -v error -nostdin -filter_threads 1 -f lavfi -i 'color=size=320x180:duration=1' -frames:v 1 -threads 1 small.png
    if ($LASTEXITCODE) { throw 'Cannot prepare thumbnail' }
    Set-Content -LiteralPath invalid.jpg -Value invalid
    if ($HaoPreview) { & .\Tests.exe --hao-preview }
    elseif ($Online) { & .\Tests.exe --online }
    else { & .\Tests.exe }
    if ($LASTEXITCODE) { throw 'Integration tests failed' }
} finally {
    Pop-Location
    $target = (Resolve-Path -LiteralPath $case).Path
    if ($target -ne [IO.Path]::GetFullPath($case) -or (Split-Path -Leaf $target) -notmatch '^WallpaperTests-[0-9a-f]{32}$') {
        throw 'Unexpected test directory'
    }
    Remove-Item -LiteralPath $target -Recurse -Force
}
