# Check the same native inputs in MSBuild and the Visual Studio project view.
$ErrorActionPreference = 'Stop'
$tools = (Resolve-Path "$PSScriptRoot/../../tools").Path
foreach ($projectFile in Get-ChildItem $tools -Recurse -File -Filter '*.vcxproj') {
    [xml]$native = Get-Content -LiteralPath $projectFile.FullName -Raw
    $configs = $native.SelectNodes("/*/*[local-name()='PropertyGroup' and @Label='Configuration']")
    if (!$configs.Count) { throw "No build configurations in $projectFile" }
    foreach ($config in $configs) {
        if ($config.PlatformToolset -ne 'v145') { throw "Expected v145 in $projectFile $($config.Condition)" }
    }
}
$shared = @{}
foreach ($file in Get-ChildItem "$tools/common" -File | Where-Object { $_.Extension -in '.cpp','.h','.rc' }) {
    $shared["..\common\$($file.Name)"] = 0
}
foreach ($name in 'device','scan','FileWriter','TSMemoryShare','StreamProducer','StreamConsumer') {
    $dir = Join-Path $tools $name
    $project = Join-Path $dir "$name.vcxproj"
    [xml]$build = Get-Content -Raw -LiteralPath $project
    [xml]$filters = Get-Content -Raw -LiteralPath "$project.filters"
    if ($build.Project.Import.Project -notcontains '..\common\Native.props') {
        throw "Missing native include paths in $name"
    }
    $inputs = "/*/*[local-name()='ItemGroup']/*[starts-with(@Include,'..\common\')]"
    $items = $build.SelectNodes($inputs)
    $view = $filters.SelectNodes($inputs)
    if ($items.Count -eq 0 -or $items.Count -ne $view.Count) {
        throw "Inconsistent shared inputs in $name"
    }
    foreach ($item in $items) {
        $path = $item.Include
        if (!$shared.ContainsKey($path) -or !(Test-Path -LiteralPath "$dir/$path")) {
            throw "Unknown shared input $path in $name"
        }
        $shared[$path]++
        $leaf = Split-Path $path -Leaf
        if ((Test-Path -LiteralPath "$dir/$leaf") -or (Test-Path -LiteralPath "$dir/src/$leaf")) {
            throw "Local copy shadows $path in $name"
        }
        $kind = $item.LocalName
        if (!($view | Where-Object { $_.LocalName -eq $kind -and $_.Include -eq $path })) {
            throw "Missing $kind filter for $path in $name"
        }
    }
}
foreach ($path in $shared.Keys) {
    if ($shared[$path] -lt 2) { throw "Expected multiple projects to reference $path" }
}
Write-Host "Verified $($shared.Count) shared native inputs across six projects"
