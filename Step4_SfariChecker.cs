using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CsvHelper;
using CsvHelper.Configuration;

public static class Step4_SfariChecker
{
    // ——— Класс для результата проверки ———
    private class CheckedGene
    {
        public string Gene { get; set; } = "";
        public int AutismConnections { get; set; }
        public double AvgScore { get; set; }
        public List<string> ConnectedTo { get; set; } = new();
        public double? BrainTPM { get; set; }
        public double? Pli { get; set; }
        public double? LoEuf { get; set; }
        public bool InSfari { get; set; }
    }

    public static async Task Run()
    {
        const string inputDir = "inputFiles/3step";
        const string outputDir = "inputFiles/4step-final";
        
        // Создаём выходные папки, если их нет
        Directory.CreateDirectory(outputDir);
        
        Console.WriteLine("🔍 Запуск Step 4: проверка генов в базе SFARI...");
        Console.WriteLine();

        // 1. Загрузка отфильтрованных кандидатов
        var filteredGenes = LoadFilteredCandidates(inputDir);
        if (filteredGenes == null || filteredGenes.Count == 0)
        {
            Console.WriteLine("❌ Отфильтрованные кандидаты не найдены");
            return;
        }

        Console.WriteLine($"📋 Загружено {filteredGenes.Count} кандидатов для проверки");
        Console.WriteLine();

        // 2. Проверка каждого гена в базе SFARI
        var checkedGenes = new List<CheckedGene>();
        using var client = new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(10); // Таймаут для запросов

        int total = filteredGenes.Count;
        int current = 0;

        foreach (var gene in filteredGenes)
        {
            current++;
            try
            {
                var url = $"https://gene.sfari.org/database/human-gene/{gene.Gene}";
                var resp = await client.GetAsync(url);
                bool inSfari = resp.StatusCode == System.Net.HttpStatusCode.OK;

                var checkedGene = new CheckedGene
                {
                    Gene = gene.Gene,
                    AutismConnections = gene.AutismConnections,
                    AvgScore = gene.AvgScore,
                    ConnectedTo = gene.ConnectedTo,
                    BrainTPM = gene.BrainTPM,
                    Pli = gene.Pli,
                    LoEuf = gene.LoEuf,
                    InSfari = inSfari
                };
                checkedGenes.Add(checkedGene);

                string status = inSfari ? "✅ В базе" : "🆕 NEW!";
                Console.WriteLine($"[{current}/{total}] {gene.Gene,-15} | SFARI: {status,-12} | связи: {gene.AutismConnections,2}");

                // Небольшая задержка, чтобы не перегружать сервер
                await Task.Delay(500);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{current}/{total}] {gene.Gene,-15} | ❌ Ошибка: {ex.Message}");
                // Добавляем ген с ошибкой как "не в базе" для безопасности
                checkedGenes.Add(new CheckedGene
                {
                    Gene = gene.Gene,
                    AutismConnections = gene.AutismConnections,
                    AvgScore = gene.AvgScore,
                    ConnectedTo = gene.ConnectedTo,
                    BrainTPM = gene.BrainTPM,
                    Pli = gene.Pli,
                    LoEuf = gene.LoEuf,
                    InSfari = false
                });
            }
        }

        Console.WriteLine();
        Console.WriteLine($"✅ Проверка завершена: {checkedGenes.Count} генов");

        // 3. Разделение на новые и существующие
        var newGenes = checkedGenes.Where(g => !g.InSfari).OrderByDescending(g => g.AutismConnections).ToList();
        var existingGenes = checkedGenes.Where(g => g.InSfari).OrderByDescending(g => g.AutismConnections).ToList();

        Console.WriteLine($"   🆕 Новых кандидатов (не в SFARI): {newGenes.Count}");
        Console.WriteLine($"   ✅ Уже в базе SFARI: {existingGenes.Count}");
        Console.WriteLine();

        // 4. Сохранение результатов
        SaveResults(checkedGenes, newGenes, existingGenes, outputDir);

        // 5. Генерация отчёта
        GenerateReport(newGenes, existingGenes, outputDir);

        Console.WriteLine($"\n📁 Результаты сохранены в: {outputDir}");
        Console.WriteLine($"   • all_checked_genes.csv/json - все проверенные гены");
        Console.WriteLine($"   • new_candidates.csv/json - только новые кандидаты");
        Console.WriteLine($"   • existing_in_sfari.csv/json - гены, уже в базе");
        Console.WriteLine($"   • final_report.md - итоговый отчёт");
    }

    // ——— Загрузка отфильтрованных кандидатов ———
    private static List<CheckedGene> LoadFilteredCandidates(string inputDir)
    {
        string[] paths = { 
            Path.Combine(inputDir, "candidate_genes_filtered.csv"), 
            Path.Combine(inputDir, "candidate_genes_filtered.json") 
        };
        string found = paths.FirstOrDefault(File.Exists);

        if (found == null)
        {
            Console.WriteLine("❌ candidate_genes_filtered.csv/json не найдены");
            return null;
        }

        try
        {
            if (found.EndsWith(".json"))
            {
                var json = File.ReadAllText(found);
                var candidates = JsonSerializer.Deserialize<List<CheckedGene>>(json) ?? new();
                return candidates;
            }
            else
            {
                using var reader = new StreamReader(found);
                var config = new CsvConfiguration(CultureInfo.InvariantCulture)
                {
                    HeaderValidated = null,
                    MissingFieldFound = null
                };
                using var csv = new CsvReader(reader, config);
                return csv.GetRecords<CheckedGene>().ToList();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Ошибка при чтении {found}: {ex.Message}");
            return null;
        }
    }

    // ——— Сохранение результатов ———
    private static void SaveResults(List<CheckedGene> allGenes, List<CheckedGene> newGenes, List<CheckedGene> existingGenes, string outputDir)
    {
        // Все проверенные гены
        SaveGenes(allGenes, Path.Combine(outputDir, "all_checked_genes"));
        
        // Только новые кандидаты
        SaveGenes(newGenes, Path.Combine(outputDir, "new_candidates"));
        
        // Гены, уже в базе
        SaveGenes(existingGenes, Path.Combine(outputDir, "existing_in_sfari"));
    }

    private static void SaveGenes(List<CheckedGene> genes, string basePath)
    {
        // CSV
        using (var w = new StreamWriter(basePath + ".csv"))
        using (var csv = new CsvWriter(w, new CsvConfiguration(CultureInfo.InvariantCulture)))
        {
            csv.WriteHeader<CheckedGene>();
            csv.NextRecord();
            foreach (var g in genes)
            {
                csv.WriteField(g.Gene);
                csv.WriteField(g.AutismConnections);
                csv.WriteField(g.AvgScore.ToString("F0"));
                csv.WriteField(string.Join(";", g.ConnectedTo));
                csv.WriteField(g.BrainTPM?.ToString("F1") ?? "");
                csv.WriteField(g.Pli?.ToString("F3") ?? "");
                csv.WriteField(g.LoEuf?.ToString("F3") ?? "");
                csv.WriteField(g.InSfari ? "Yes" : "No");
                csv.NextRecord();
            }
        }

        // JSON
        var json = JsonSerializer.Serialize(genes, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(basePath + ".json", json);
    }

    // ——— Генерация отчёта ———
    private static void GenerateReport(List<CheckedGene> newGenes, List<CheckedGene> existingGenes, string outputDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Итоговый отчёт: проверка кандидатных генов в базе SFARI");
        sb.AppendLine();
        sb.AppendLine($"- Дата: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"- Всего проверено: {newGenes.Count + existingGenes.Count} генов");
        sb.AppendLine($"- 🆕 **Новых кандидатов (не в SFARI): {newGenes.Count}**");
        sb.AppendLine($"- ✅ Уже в базе SFARI: {existingGenes.Count}");
        sb.AppendLine();

        if (newGenes.Count > 0)
        {
            sb.AppendLine("## 🆕 Топ-10 новых кандидатов (не в базе SFARI)");
            sb.AppendLine();
            sb.AppendLine("| # | Ген | Связи | pLI | LOEUF | Мозг TPM | Статус |");
            sb.AppendLine("|---|-----|-------|-----|--------|----------|--------|");

            for (int i = 0; i < Math.Min(10, newGenes.Count); i++)
            {
                var g = newGenes[i];
                sb.AppendLine($"| {i + 1} | **{g.Gene}** | {g.AutismConnections} | {g.Pli?.ToString("F2") ?? "—"} | {g.LoEuf?.ToString("F2") ?? "—"} | {g.BrainTPM?.ToString("F1") ?? "—"} | 🆕 NEW |");
            }

            sb.AppendLine();
            sb.AppendLine("### Рекомендации для новых кандидатов:");
            sb.AppendLine();
            sb.AppendLine("1. **Проверка в литературе** — поиск публикаций о связи гена с аутизмом");
            sb.AppendLine("2. **Анализ мутаций** — поиск de novo мутаций в базах данных (Decipher, gnomAD)");
            sb.AppendLine("3. **Функциональный анализ** — изучение биологических путей и взаимодействий");
            sb.AppendLine("4. **Экспериментальная валидация** — функциональные исследования");
            sb.AppendLine("5. **Подача в SFARI** — рассмотрение для добавления в базу данных");
            sb.AppendLine();

            if (newGenes.Count > 0)
            {
                var top = newGenes[0];
                sb.AppendLine($"### 🔍 Приоритетный кандидат: {top.Gene}");
                sb.AppendLine();
                sb.AppendLine($"Ген **{top.Gene}** имеет {top.AutismConnections} связей с известными генами аутизма ({string.Join(", ", top.ConnectedTo.Take(5))}). ");
                if (top.Pli.HasValue) sb.AppendLine($"pLI = {top.Pli:F2} (высокая непереносимость к LoF-мутациям). ");
                if (top.BrainTPM.HasValue) sb.AppendLine($"Экспрессируется в мозге (TPM = {top.BrainTPM:F1}). ");
                sb.AppendLine();
                sb.AppendLine("**Рекомендуется:**");
                sb.AppendLine("- Детальный анализ функциональных путей");
                sb.AppendLine("- Поиск мутаций в когортах пациентов с аутизмом");
                sb.AppendLine("- Экспериментальная валидация in vitro/in vivo");
            }
        }

        if (existingGenes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## ✅ Гены, уже присутствующие в базе SFARI");
            sb.AppendLine();
            sb.AppendLine($"Всего: {existingGenes.Count} генов");
            sb.AppendLine();
            sb.AppendLine("Эти гены уже известны и присутствуют в базе данных SFARI. ");
            sb.AppendLine("Результаты подтверждают корректность метода поиска кандидатов.");
        }

        string reportPath = Path.Combine(outputDir, "final_report.md");
        File.WriteAllText(reportPath, sb.ToString());
    }
}

