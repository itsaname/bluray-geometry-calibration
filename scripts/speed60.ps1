$env:DOTNET_ROOT = 'D:\BD-CGH\dotnet'
$env:DOTNET_ROLL_FORWARD = 'LatestMajor'
$exe = 'D:\BD-CGH\work\bdrt\bluray-geometry-calibration.exe'
$out = 'D:\BD-CGH\work\bdrt\speed60.log'
$runs = @(@(4500, 'a'), @(18000, 'a'), @(4500, 'b'), @(18000, 'b'))
foreach ($r in $runs) {
    $speed = $r[0]
    $tag = $r[1]
    "[$(Get-Date -Format o)] start speed=$speed tag=$tag" | Out-File $out -Append -Encoding utf8
    & $exe calibrate --drive E: --points 60 --angles 12 --speed $speed `
        --json "D:\BD-CGH\work\bdrt\speed60-$speed-$tag.json" `
        --csv "D:\BD-CGH\work\bdrt\speed60-$speed-$tag.csv" --quiet 2>&1 |
        Out-File $out -Append -Encoding utf8
    "[$(Get-Date -Format o)] done speed=$speed tag=$tag" | Out-File $out -Append -Encoding utf8
}
