using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CsvHelper;
using CsvHelper.Configuration;

public static class Step3_FilterCandidates
{
    // ——— Вложенный класс ———
    private class CandidateRecord
    {
        public string Gene { get; set; } = "";
        public int AutismConnections { get; set; }
        public double AvgScore { get; set; }
        public List<string> ConnectedTo { get; set; } = new();
        // Доп. поля для фильтрации (будут заполнены из внешних данных)
        public double? BrainTPM { get; set; }
        public double? Pli { get; set; }
        public double? LoEuf { get; set; }
    }

    // ——— Параметры фильтрации (можно вынести в конфиг) ———
    private const int MinConnections = 15;
    private const double MinBrainTPM = 5.0;
    private const double MinPli = 0.9;
    private const double MaxLoEuf = 0.35;

    // ——— Белый/чёрный списки ———
    private static readonly HashSet<string> Whitelist = new(StringComparer.OrdinalIgnoreCase)
    {
        "UBE3A", "UBQLN2", "CHD8", "ADNP", "ARID1B", "DYRK1A", "POGZ", "KMT2E", "ASH1L", "USP7", "USP9X"
    };

    private static readonly HashSet<string> NoisePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "RPS", "RPL", "MRPS", "MRPL", "HSP", "PSMA", "PSMB", "UBA", "ACTB", "GAPDH",
        "TUB", "EEF", "EIF", "NCL", "NPM1", "HMGB", "DNAJ", "RBM", "SNR", "DDX"
    };

    private static bool IsNoise(string symbol) =>
        !string.IsNullOrWhiteSpace(symbol) &&
        !Whitelist.Contains(symbol) &&
        NoisePrefixes.Any(p => symbol.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    // ——— Основной метод ———
    public static void Run()
    {
        const string inputDir = "inputFiles/3step";
        const string step2InputDir = "inputFiles/2step"; // для aliases и результатов Step2
        
        // Создаём выходные папки, если их нет (сохраняем в ту же папку, где входные)
        Directory.CreateDirectory(inputDir);
        
        Console.WriteLine("🧹 Запуск Step 3: фильтрация кандидатов...");

        // 1. Загрузка кандидатов (результаты Step2 находятся в inputFiles/3step)
        var candidates = LoadCandidates(inputDir);
        if (candidates == null || candidates.Count == 0) return;

        // 2. Загрузка доп. данных (если есть)
        var gnomad = LoadGnomad(inputDir);
        var gtex = LoadGtex(inputDir, step2InputDir);

        // 3. Обогащение записей
        foreach (var c in candidates)
        {
            if (gnomad.TryGetValue(c.Gene, out var g)) { c.Pli = g.Pli; c.LoEuf = g.LoEuf; }
            if (gtex.TryGetValue(c.Gene, out double tpm)) { c.BrainTPM = tpm; }
        }

        // 4. Фильтрация
        var stage1 = candidates.Where(c => !IsNoise(c.Gene)).ToList();
        var stage2 = stage1.Where(c => c.AutismConnections >= MinConnections).ToList();
        var stage3 = stage2.Where(c => c.BrainTPM == null || c.BrainTPM >= MinBrainTPM).ToList();
        var stage4 = stage3.Where(c =>
            c.Pli == null || c.LoEuf == null ||
            (c.Pli >= MinPli && c.LoEuf <= MaxLoEuf)
        ).ToList();

        var filtered = stage4
            .OrderByDescending(c => c.AutismConnections)
            .ThenByDescending(c => c.Pli ?? 0)
            .ThenByDescending(c => c.BrainTPM ?? 0)
            .ToList();

        Console.WriteLine($"📊 Фильтрация:");
        Console.WriteLine($"   Исходно:            {candidates.Count,4} генов");
        Console.WriteLine($"   После удаления шума: {stage1.Count,4}");
        Console.WriteLine($"   ≥{MinConnections} связей:      {stage2.Count,4}");
        Console.WriteLine($"   Мозг (TPM≥{MinBrainTPM}):       {stage3.Count,4}");
        Console.WriteLine($"   pLI/LOEUF:           {stage4.Count,4}");
        Console.WriteLine($"✅ Окончательно:        {filtered.Count,4} генов");

        // 5. Сохранение
        SaveCandidates(filtered, Path.Combine(inputDir, "candidate_genes_filtered"));

        // 6. Отчёт
        GenerateReport(filtered, stage1.Count - filtered.Count, inputDir);

        Console.WriteLine($"\n📁 Результаты:");
        Console.WriteLine($"   • {Path.Combine(inputDir, "candidate_genes_filtered.csv")}");
        Console.WriteLine($"   • {Path.Combine(inputDir, "candidate_genes_filtered.json")}");
        Console.WriteLine($"   • {Path.Combine(inputDir, "report_summary.md")}");
    }

    // ——— Загрузка кандидатов ———
    private static List<CandidateRecord> LoadCandidates(string step2OutputDir)
    {
        string[] paths = { 
            Path.Combine(step2OutputDir, "candidate_genes.csv"), 
            Path.Combine(step2OutputDir, "candidate_genes.json") 
        };
        string found = paths.FirstOrDefault(File.Exists);

        if (found == null)
        {
            Console.WriteLine("❌ candidate_genes.csv/json не найдены");
            return null;
        }

        try
        {
            if (found.EndsWith(".json"))
            {
                var json = File.ReadAllText(found);
                return JsonSerializer.Deserialize<List<CandidateRecord>>(json) ?? new();
            }
            else
            {
                using var reader = new StreamReader(found);
                var config = new CsvConfiguration(CultureInfo.InvariantCulture)
                {
                    HeaderValidated = null, // Игнорируем отсутствующие заголовки
                    MissingFieldFound = null // Игнорируем отсутствующие поля
                };
                using var csv = new CsvReader(reader, config);
                return csv.GetRecords<CandidateRecord>().ToList();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Ошибка при чтении {found}: {ex.Message}");
            return null;
        }
    }

    // ——— Загрузка gnomAD ———
    // Ожидает файл: gnomad.v4.1.constraint_metrics.tsv (скачан с https://gnomad.broadinstitute.org/downloads)
    private static Dictionary<string, (double? Pli, double? LoEuf)> LoadGnomad(string inputDir)
    {
        string path = Path.Combine(inputDir, "gnomad.v4.1.constraint_metrics.tsv");
        if (!File.Exists(path)) return new();

        var data = new Dictionary<string, (double?, double?)>();
        try
        {
            var lines = File.ReadAllLines(path);
            int geneIdx = -1, pLiIdx = -1, loeufIdx = -1;

            var headers = lines[0].Split('\t');
            for (int i = 0; i < headers.Length; i++)
            {
                var h = headers[i];
                if (h == "gene") geneIdx = i;
                else if (h == "pLI") pLiIdx = i;
                else if (h == "oe_lof_upper") loeufIdx = i; // LOEUF proxy
            }

            if (geneIdx == -1 || pLiIdx == -1 || loeufIdx == -1)
            {
                Console.WriteLine("⚠️ gnomAD: не найдены колонки gene/pLI/oe_lof_upper — пропускаем");
                return data;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                var parts = lines[i].Split('\t');
                if (parts.Length <= Math.Max(geneIdx, Math.Max(pLiIdx, loeufIdx))) continue;

                string gene = parts[geneIdx];
                double? pLi = double.TryParse(parts[pLiIdx], out var p) ? p : null;
                double? loeuf = double.TryParse(parts[loeufIdx], out var l) ? l : null;

                if (!string.IsNullOrWhiteSpace(gene))
                    data[gene] = (pLi, loeuf);
            }

            Console.WriteLine($"✅ Загружено gnomAD-данных: {data.Count} генов");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ gnomAD: ошибка загрузки — {ex.Message}");
        }
        return data;
    }

    // ——— Загрузка GTEx (мозговая экспрессия) ———
    // Ожидает: GTEx_Analysis_2025-04-30_v10_RNASeQCv2.3.6_gene_tpm.gct
    private static Dictionary<string, double> LoadGtex(string inputDir, string step2InputDir)
    {
        string path = Path.Combine(inputDir, "GTEx_v10_brain_tpm.tsv");
        if (!File.Exists(path)) return new();

        var data = new Dictionary<string, double>();
        try
        {
            // Загружаем маппинг ENSG → символ из aliases (если доступен)
            var ensgToSymbol = new Dictionary<string, string>();
            string aliasPath = Path.Combine(step2InputDir, "9606.protein.aliases.v12.0.txt");
            if (File.Exists(aliasPath))
            {
                foreach (var line in File.ReadLines(aliasPath, Encoding.UTF8).Skip(1))
                {
                    var p = line.Trim('\r', '\n').Split('\t');
                    if (p.Length < 2) continue;
                    string id = p[0], alias = p[1], src = p.Length > 2 ? p[2] : "";
                    // Ищем по Ensembl ID (формат: ENSP... или ENSG...)
                    if ((src is "Ensembl" or "Ensembl_HGNC" or "Gene_Name") && !string.IsNullOrEmpty(alias))
                    {
                        // Если ID начинается с ENSG, используем его напрямую
                        if (id.StartsWith("9606.ENSP", StringComparison.OrdinalIgnoreCase))
                        {
                            // Можно попытаться найти соответствующий ENSG через другой файл
                            // Пока пропускаем, так как нужен дополнительный маппинг ENSP → ENSG
                        }
                        // Если в aliases есть ENSG напрямую, используем
                        if (id.Contains("ENSG", StringComparison.OrdinalIgnoreCase))
                        {
                            string ensg = id.Contains('.') ? id.Split('.')[1] : id;
                            ensgToSymbol[ensg] = alias;
                        }
                    }
                }
                Console.WriteLine($"   Загружено {ensgToSymbol.Count} ENSG→символ маппингов");
            }

            var lines = File.ReadAllLines(path);
            // Первые 2 строки — заголовок GCT; 3-я — образцы
            if (lines.Length < 3) return data;

            var samples = lines[2].Split('\t').Skip(2).ToArray(); // первые 2 — Name, Description
            var brainIndices = new List<int>();
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].Contains("Brain", StringComparison.OrdinalIgnoreCase))
                    brainIndices.Add(i);
            }

            if (brainIndices.Count == 0)
            {
                Console.WriteLine("⚠️ GTEx: не найдено образцов мозга — пропускаем");
                return data;
            }

            for (int i = 3; i < lines.Length; i++)
            {
                var parts = lines[i].Split('\t');
                if (parts.Length < 3) continue;

                string ensgId = parts[0].Split('.')[0]; // ENSG00000123456.7 → ENSG00000123456
                var values = parts.Skip(2).Select(x => double.TryParse(x, out var v) ? v : 0.0).ToArray();

                // Берём медиану по мозговым тканям
                var brainVals = brainIndices.Select(idx => values[idx]).Where(v => v > 0).ToArray();
                if (brainVals.Length > 0)
                {
                    double median = brainVals.OrderBy(x => x).ElementAt(brainVals.Length / 2);
                    
                    // Пытаемся найти символ гена
                    string geneSymbol = ensgToSymbol.TryGetValue(ensgId, out string sym) ? sym : null;
                    
                    // Если нашли символ, используем его; иначе используем ENSG ID
                    // (но это не сработает при поиске по символам, поэтому лучше пропустить)
                    if (!string.IsNullOrEmpty(geneSymbol))
                    {
                        data[geneSymbol] = median;
                    }
                    // Если символ не найден, но в parts[1] может быть описание с символом
                    else if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]))
                    {
                        // Попытка извлечь символ из описания (формат может быть разным)
                        string desc = parts[1];
                        // Если описание содержит символ гена (обычно в начале или в скобках)
                        if (!desc.Contains("ENSG", StringComparison.OrdinalIgnoreCase) && desc.Length < 20)
                        {
                            data[desc.Trim()] = median;
                        }
                    }
                }
            }

            Console.WriteLine($"✅ Загружено GTEx-данных: {data.Count} генов (медиана по мозгу)");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ GTEx: ошибка загрузки — {ex.Message}");
        }
        return data;
    }

    // ——— Сохранение ———
    private static void SaveCandidates(List<CandidateRecord> list, string basePath)
    {
        // CSV
        using (var w = new StreamWriter(basePath + ".csv"))
        using (var csv = new CsvWriter(w, new CsvConfiguration(CultureInfo.InvariantCulture)))
        {
            csv.WriteHeader<CandidateRecord>();
            csv.NextRecord();
            foreach (var r in list)
            {
                csv.WriteField(r.Gene);
                csv.WriteField(r.AutismConnections);
                csv.WriteField(r.AvgScore.ToString("F0"));
                csv.WriteField(string.Join(";", r.ConnectedTo));
                csv.WriteField(r.BrainTPM?.ToString("F1") ?? "");
                csv.WriteField(r.Pli?.ToString("F3") ?? "");
                csv.WriteField(r.LoEuf?.ToString("F3") ?? "");
                csv.NextRecord();
            }
        }

        // JSON
        var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(basePath + ".json", json);
    }

    // ——— Генерация отчёта ———
    private static void GenerateReport(List<CandidateRecord> filtered, int removedNoise, string outputDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Отчёт по фильтрации кандидатных генов");
        sb.AppendLine();
        sb.AppendLine($"- Дата: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"- Всего кандидатов до фильтрации: {filtered.Count + removedNoise}");
        sb.AppendLine($"- Оставлено после фильтрации: **{filtered.Count}**");
        sb.AppendLine();
        sb.AppendLine("## Критерии:");
        sb.AppendLine($"- ✅ Не шум (`RPS/RPL/ACTB/...`), кроме белого списка");
        sb.AppendLine($"- ✅ ≥{MinConnections} связей с high-confidence SFARI-генами");
        sb.AppendLine($"- ✅ Экспрессия в мозге ≥{MinBrainTPM} TPM (если данные есть)");
        sb.AppendLine($"- ✅ pLI ≥ {MinPli} **и** LOEUF ≤ {MaxLoEuf} (если данные есть)");
        sb.AppendLine();
        sb.AppendLine("## Топ-10 кандидатов");
        sb.AppendLine("| # | Ген | Связи | pLI | LOEUF | Мозг TPM | Связан с |");
        sb.AppendLine("|---|-----|-------|-----|--------|----------|----------|");

        for (int i = 0; i < Math.Min(10, filtered.Count); i++)
        {
            var c = filtered[i];
            string conn = string.Join(", ", c.ConnectedTo.Take(3));
            if (c.ConnectedTo.Count > 3) conn += ", …";
            sb.AppendLine($"| {i + 1} | **{c.Gene}** | {c.AutismConnections} | {c.Pli?.ToString("F2") ?? "—"} | {c.LoEuf?.ToString("F2") ?? "—"} | {c.BrainTPM?.ToString("F1") ?? "—"} | {conn} |");
        }

        if (filtered.Count > 0)
        {
            var top = filtered[0];
            sb.AppendLine();
            sb.AppendLine($"## 🔍 Гипотеза для {top.Gene}");
            sb.AppendLine($"Ген **{top.Gene}** имеет {top.AutismConnections} связей с известными генами аутизма ({string.Join(", ", top.ConnectedTo.Take(5))}), ");
            if (top.Pli.HasValue) sb.AppendLine($"pLI = {top.Pli:F2} (высокая непереносимость к LoF-мутациям), ");
            if (top.BrainTPM.HasValue) sb.AppendLine($"экспрессируется в мозге (TPM = {top.BrainTPM:F1}). ");
            sb.AppendLine("→ **Рекомендуется**: проверка в SFARI, поиск de novo мутаций в Decipher/gnomAD.");
        }

        string reportPath = Path.Combine(outputDir, "report_summary.md");
        File.WriteAllText(reportPath, sb.ToString());
    }
}