<#
.SYNOPSIS
    Готовит релиз модов dev.txt для core.txt: копирует собранные dll и исходники в папку для выкладки под
    именами файлов релиза, считает их SHA-256 и размеры, переписывает release.json и печатает команду
    gh release create. Сам ничего не выкладывает и в Windhawk ничего не ставит.

.DESCRIPTION
    release.json вшивается в Core.exe (build.ps1). core.txt качает файлы из релиза с тегом из манифеста
    (https://github.com/cxxperman/core.txt/releases/download/<тег>/<файл>) и ставит в Windhawk только те,
    у которых совпали размер и SHA-256 — и в обычном запуске, и ещё раз в повышенном.

    Что писать в Windhawk — id (local@<@id>), версия, имя, include, exclude, architecture — берётся из шапки
    .wh.cpp, как это делает сам Windhawk. Тег — windhawk-mods-style-<версия>-apps-<версия>: новая версия
    любого мода — новый релиз, прежние остаются для core.txt, которые его ещё ждут.

    Порядок: собрать dll (build-mod.ps1, для devtxt-apps — оба -Target), запустить этот скрипт, выложить
    релиз напечатанной командой, затем собрать core.txt (..\..\build.ps1) — с новым release.json внутри.

.EXAMPLE
    .\publish.ps1 -StyleDll D:\out\local@devtxt-style_1.1.1.dll -AppsDll64 D:\x64\local@devtxt-apps_1.0.0.dll -AppsDll32 D:\x86\local@devtxt-apps_1.0.0.dll
#>
param(
    # Собранная x64-dll «dev.txt — оформление»
    [Parameter(Mandatory = $true)] [string]$StyleDll,
    # Собранные dll «dev.txt — программы»: x64 и x86
    [Parameter(Mandatory = $true)] [string]$AppsDll64,
    [Parameter(Mandatory = $true)] [string]$AppsDll32,
    # Куда сложить файлы для выкладки: внутри — папка с именем тега
    [string]$OutDir = (Join-Path ([IO.Path]::GetTempPath()) 'devtxt-windhawk-mods')
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

# Шапка мода: // ==WindhawkMod== … // ==/WindhawkMod==; @include, @exclude, @architecture бывают по нескольку
function Read-Header([string]$file) {
    $text = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)
    $m = [regex]::Match($text, '(?s)// ==WindhawkMod==(.*?)// ==/WindhawkMod==')
    if (-not $m.Success) { throw "Нет шапки мода в $file" }
    $h = @{ include = @(); exclude = @(); architecture = @() }
    foreach ($line in $m.Groups[1].Value -split "`n") {
        $l = [regex]::Match($line.Trim(), '^//\s*@(\S+)\s+(.*)$')
        if (-not $l.Success) { continue }
        $k = $l.Groups[1].Value
        $v = $l.Groups[2].Value.Trim()
        if ($k -in 'include', 'exclude', 'architecture') { $h[$k] += $v } else { $h[$k] = $v }
    }
    foreach ($k in 'id', 'version', 'name') { if (-not $h[$k]) { throw "В шапке $file нет @$k" } }
    if ($h.include.Count -eq 0) { throw "В шапке $file нет @include" }
    $h
}

function Sha([string]$file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
function J([string]$s) { '"' + $s.Replace('\', '\\').Replace('"', '\"') + '"' }

$plan = @(
    @{ Source = 'devtxt-style.wh.cpp'; Dlls = [ordered]@{ '64' = $StyleDll } },
    @{ Source = 'devtxt-apps.wh.cpp'; Dlls = [ordered]@{ '32' = $AppsDll32; '64' = $AppsDll64 } }
)

$mods = @()
foreach ($p in $plan) {
    $src = Join-Path $here $p.Source
    $h = Read-Header $src
    $short = $h.id -replace '^local@', ''
    $mod = [ordered]@{
        Id = "local@$short"; Short = $short; Version = $h.version; Name = $h.name
        Include = ($h.include -join '|'); Exclude = ($h.exclude -join '|')
        # Одна архитектура — так и пишется в реестр; несколько или ни одной — пусто, как у Windhawk
        Architecture = $(if ($h.architecture.Count -eq 1) { $h.architecture[0] } else { '' })
        SourceFile = $src; Dlls = [ordered]@{}
    }
    foreach ($arch in $p.Dlls.Keys) {
        $dll = (Resolve-Path -LiteralPath $p.Dlls[$arch]).Path
        # build-mod.ps1 называет dll <id>_<версия>.dll: dll от другой версии исходника — ошибка
        if ((Split-Path $dll -Leaf) -notlike "*_$($h.version).dll") { throw "$dll — не версия $($h.version) из $($p.Source)" }
        $need = if ($arch -eq '64') { 'x86-64' } else { 'x86' }
        if ($h.architecture.Count -gt 0 -and $h.architecture -notcontains $need) { throw "$($p.Source) не собирается под $need" }
        $mod.Dlls[$arch] = $dll
    }
    $mods += $mod
}

$tag = 'windhawk-mods-' + (($mods | ForEach-Object { ($_.Short -replace '^devtxt-', '') + '-' + $_.Version }) -join '-')
$dir = Join-Path $OutDir $tag
if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dir | Out-Null

# Копия под именем файла релиза; сумма и размер — уже у копии
function Put([string]$from, [string]$name) {
    $to = Join-Path $dir $name
    Copy-Item -LiteralPath $from -Destination $to
    [ordered]@{ Name = $name; Sha = (Sha $to); Size = (Get-Item -LiteralPath $to).Length; Path = $to }
}
function AssetJson($a) { '{ "asset": ' + (J $a.Name) + ', "sha256": ' + (J $a.Sha) + ', "size": ' + $a.Size + ' }' }

$assets = @()
$json = @('{', ('  "tag": ' + (J $tag) + ','), '  "mods": [')
for ($i = 0; $i -lt $mods.Count; $i++) {
    $m = $mods[$i]
    $source = Put $m.SourceFile "$($m.Short)-$($m.Version).wh.cpp"
    $assets += $source
    $dlls = @()
    foreach ($arch in $m.Dlls.Keys) {
        $a = Put $m.Dlls[$arch] ("$($m.Short)-$($m.Version)-" + $(if ($arch -eq '64') { 'x64' } else { 'x86' }) + '.dll')
        $assets += $a
        $dlls += ('        ' + (J $arch) + ': ' + (AssetJson $a))
    }
    $json += '    {'
    $json += '      "id": ' + (J $m.Id) + ','
    $json += '      "version": ' + (J $m.Version) + ','
    $json += '      "name": ' + (J $m.Name) + ','
    $json += '      "include": ' + (J $m.Include) + ','
    $json += '      "exclude": ' + (J $m.Exclude) + ','
    $json += '      "architecture": ' + (J $m.Architecture) + ','
    $json += '      "source": ' + (AssetJson $source) + ','
    $json += '      "dll": {'
    $json += ($dlls -join ",`n")
    $json += '      }'
    $json += '    }' + $(if ($i -lt $mods.Count - 1) { ',' } else { '' })
}
$json += '  ]'
$json += '}'
$manifest = Join-Path $here 'release.json'
[IO.File]::WriteAllText($manifest, ($json -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))

Write-Host "Файлы релиза: $dir"
foreach ($a in $assets) { Write-Host ("  {0}  {1,10:n0}  {2}" -f $a.Sha, $a.Size, $a.Name) }
Write-Host "Манифест переписан: $manifest"
Write-Host ''
$title = 'Моды dev.txt для Windhawk: ' + (($mods | ForEach-Object { "$($_.Short) $($_.Version)" }) -join ', ')
$notes = 'Файлы для раздела «Оформление Windows» в core.txt — он скачивает и ставит их сам. Исходники — рядом, GPL-3.0.'
$files = ($assets | ForEach-Object { '"' + $_.Path + '"' }) -join ' '
# --latest=false: «последним» релизом репозитория остаётся сам core.txt
Write-Host "gh release create $tag --repo cxxperman/core.txt --title `"$title`" --notes `"$notes`" --latest=false $files"
Write-Host ''
Write-Host 'После выкладки соберите core.txt (build.ps1): release.json вшивается в Core.exe.'
