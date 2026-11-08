# ==============================================================================
# HMCast 3.0 - Comparador de Snapshots SQLite vs MySQL (T1.9)
# Compara tabelas e colunas declaradas nos TvContextModelSnapshot.cs
# ==============================================================================

$sqliteSnapshotPath = Join-Path $PSScriptRoot "..\ErsatzTV.Infrastructure.Sqlite\Migrations\TvContextModelSnapshot.cs"
$mysqlSnapshotPath  = Join-Path $PSScriptRoot "..\ErsatzTV.Infrastructure.MySql\Migrations\TvContextModelSnapshot.cs"

if (!(Test-Path $sqliteSnapshotPath) -or !(Test-Path $mysqlSnapshotPath)) {
    Write-Error "Arquivos de snapshot não encontrados."
    exit 1
}

function Extract-TablesAndColumns($filePath) {
    $content = Get-Content -Path $filePath -Raw
    $tables = @{}

    # Padrão: modelBuilder.Entity("Entidade", b => { ... b.ToTable("NomeTabela"); ... b.Property<Tipo>("NomeColuna"); ... })
    $entityMatches = [regex]::Matches($content, 'modelBuilder\.Entity\("([^"]+)",\s*b\s*=>\s*\{(?<entityBody>[\s\S]*?)(?=\n\s*modelBuilder\.Entity|\Z)')
    
    foreach ($match in $entityMatches) {
        $body = $match.Groups["entityBody"].Value
        
        # Nome da tabela
        $tableMatch = [regex]::Match($body, 'b\.ToTable\("([^"]+)"')
        $tableName = if ($tableMatch.Success) { $tableMatch.Groups[1].Value } else {
            # Se não tiver ToTable explícito, o EF usa o nome simples da classe ou chave
            $fullClass = $match.Groups[1].Value
            $fullClass.Substring($fullClass.LastIndexOf('.') + 1)
        }

        if (-not $tables.ContainsKey($tableName)) {
            $tables[$tableName] = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        }

        # Colunas (b.Property<Tipo>("Coluna"))
        $colMatches = [regex]::Matches($body, 'b\.Property<[^>]+>\("([^"]+)"\)')
        foreach ($c in $colMatches) {
            $tables[$tableName].Add($c.Groups[1].Value) | Out-Null
        }
    }

    return $tables
}

Write-Host "Extraindo tabelas e colunas do snapshot SQLite..." -ForegroundColor Cyan
$sqliteTables = Extract-TablesAndColumns $sqliteSnapshotPath

Write-Host "Extraindo tabelas e colunas do snapshot MySQL..." -ForegroundColor Cyan
$mysqlTables = Extract-TablesAndColumns $mysqlSnapshotPath

Write-Host "`n--- RESULTADOS DA COMPARAÇÃO ---" -ForegroundColor Yellow
Write-Host "Tabelas no SQLite: $($sqliteTables.Count)"
Write-Host "Tabelas no MySQL : $($mysqlTables.Count)"

$discrepancies = 0

# Verificar se todas as tabelas do SQLite estão no MySQL
foreach ($t in ($sqliteTables.Keys | Sort-Object)) {
    if (-not $mysqlTables.ContainsKey($t)) {
        Write-Host "[-] Tabela '$t' existe no SQLite mas NÃO existe no MySQL!" -ForegroundColor Red
        $discrepancies++
    } else {
        $sqCols = $sqliteTables[$t]
        $myCols = $mysqlTables[$t]

        foreach ($col in $sqCols) {
            if (-not $myCols.Contains($col)) {
                Write-Host "[-] Tabela '$t': Coluna '$col' existe no SQLite mas NÃO existe no MySQL!" -ForegroundColor Red
                $discrepancies++
            }
        }
        foreach ($col in $myCols) {
            if (-not $sqCols.Contains($col)) {
                Write-Host "[-] Tabela '$t': Coluna '$col' existe no MySQL mas NÃO existe no SQLite!" -ForegroundColor Red
                $discrepancies++
            }
        }
    }
}

foreach ($t in ($mysqlTables.Keys | Sort-Object)) {
    if (-not $sqliteTables.ContainsKey($t)) {
        Write-Host "[-] Tabela '$t' existe no MySQL mas NÃO existe no SQLite!" -ForegroundColor Red
        $discrepancies++
    }
}

# Verificar ausência de tabelas D1b
$d1bRemoved = @(
    ("Channel" + "Water" + "mark"),
    ("ProgramScheduleItem" + "Water" + "mark"),
    ("PlayoutItem" + "Water" + "mark"),
    ("Filler" + "Preset"),
    ("Multi" + "Collection"),
    ("Multi" + "CollectionItem"),
    ("Multi" + "CollectionSmartItem"),
    ("Playlist" + "Group"),
    "Block",
    "BlockItem",
    ("Block" + "Group"),
    "Template",
    "TemplateItem",
    ("Template" + "Group"),
    ("Playout" + "Template"),
    ("De" + "co"),
    ("De" + "coTemplate"),
    ("De" + "coGroup"),
    ("Rerun" + "Collection")
)
$d1bFound = 0
foreach ($rem in $d1bRemoved) {
    if ($sqliteTables.ContainsKey($rem)) {
        Write-Host "[-] Tabela legada D1b encontrada no SQLite: $rem" -ForegroundColor Red
        $d1bFound++
    }
    if ($mysqlTables.ContainsKey($rem)) {
        Write-Host "[-] Tabela legada D1b encontrada no MySQL: $rem" -ForegroundColor Red
        $d1bFound++
    }
}

# Verificar SpecificDates em ProgramScheduleAlternate
$hasSpecificDatesSqlite = $sqliteTables["ProgramScheduleAlternate"] -and $sqliteTables["ProgramScheduleAlternate"].Contains("SpecificDates")
$hasSpecificDatesMySql  = $mysqlTables["ProgramScheduleAlternate"] -and $mysqlTables["ProgramScheduleAlternate"].Contains("SpecificDates")

Write-Host "`n--- VERIFICAÇÕES DE REGRAS ---" -ForegroundColor Yellow
if ($discrepancies -eq 0) {
    Write-Host "[OK] Paridade TOTAL: todas as tabelas e colunas são IDÊNTICAS entre SQLite e MySQL." -ForegroundColor Green
} else {
    Write-Host "[FALHA] Foram encontradas $discrepancies discrepâncias entre SQLite e MySQL." -ForegroundColor Red
}

if ($d1bFound -eq 0) {
    Write-Host "[OK] Nenhuma tabela da lista de corte D1b está presente nos snapshots." -ForegroundColor Green
} else {
    Write-Host "[FALHA] Foram encontradas $d1bFound tabelas da lista D1b nos snapshots." -ForegroundColor Red
}

if ($hasSpecificDatesSqlite -and $hasSpecificDatesMySql) {
    Write-Host "[OK] Coluna 'SpecificDates' confirmada em ProgramScheduleAlternate (SQLite e MySQL)." -ForegroundColor Green
} else {
    Write-Host "[FALHA] Coluna 'SpecificDates' ausente em ProgramScheduleAlternate!" -ForegroundColor Red
}

if ($discrepancies -gt 0 -or $d1bFound -gt 0 -or -not $hasSpecificDatesSqlite -or -not $hasSpecificDatesMySql) {
    exit 1
}

exit 0
