using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Step1_SfariParser
{
    // Для сериализации в JSON
    public class GeneRecord
    {
        [JsonPropertyName("symbol")] public string Symbol { get; set; } = "";
        [JsonPropertyName("score")] public int Score { get; set; }
        [JsonPropertyName("syndromic")] public bool Syndromic { get; set; }
        [JsonPropertyName("reports")] public int Reports { get; set; }
        [JsonPropertyName("eagle")] public double? Eagle { get; set; }
    }

    public class OutputJson
    {
        [JsonPropertyName("metadata")] public Metadata Metadata { get; set; } = new();
        [JsonPropertyName("genes")] public List<GeneRecord> Genes { get; set; } = new();
    }

    public class Metadata
    {
        [JsonPropertyName("generated")] public string Generated { get; set; } = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        [JsonPropertyName("source")] public string Source { get; set; } = "SFARI Gene";
        [JsonPropertyName("total_genes")] public int TotalGenes { get; set; }
    }

    public static void Run()
    {
        const string inputDir = "inputFiles/1step";
        const string outputDir = "inputFiles/2step";
        
        // Создаём выходные папки, если их нет
        Directory.CreateDirectory(outputDir);
        
        string inputPath = Path.Combine(inputDir, "sfari_genes_2025.csv");
        string csvPath = Path.Combine(outputDir, "sfari_high_confidence.csv");
        string txtPath = Path.Combine(outputDir, "sfari_symbols_high_confidence.txt");
        string jsonPath = Path.Combine(outputDir, "sfari_high_confidence.json");

        if (!File.Exists(inputPath))
        {
            Console.WriteLine($"❌ Файл не найден: {inputPath}");
            return;
        }

        var lines = File.ReadAllLines(inputPath);
        if (lines.Length < 2)
        {
            Console.WriteLine("❌ CSV-файл пуст или повреждён.");
            return;
        }

        var headers = lines[0].Split(',');
        int symbolIdx = Array.IndexOf(headers, "gene-symbol");
        int scoreIdx = Array.IndexOf(headers, "gene-score");
        int syndromicIdx = Array.IndexOf(headers, "syndromic");
        int reportsIdx = Array.IndexOf(headers, "number-of-reports");
        int eagleIdx = Array.IndexOf(headers, "eagle");

        if (symbolIdx == -1 || scoreIdx == -1)
        {
            Console.WriteLine("❌ Колонки 'gene-symbol' или 'gene-score' не найдены.");
            return;
        }

        var highConfidenceGenes = new List<GeneRecord>();

        for (int i = 1; i < lines.Length; i++)
        {
            var parts = lines[i].Split(',');
            if (parts.Length <= Math.Max(symbolIdx, scoreIdx)) continue;

            var symbol = parts[symbolIdx].Trim('"');
            var scoreStr = parts[scoreIdx].Trim('"');
            var syndromicStr = syndromicIdx != -1 && parts.Length > syndromicIdx ? parts[syndromicIdx].Trim('"') : "0";
            var reportsStr = reportsIdx != -1 && parts.Length > reportsIdx ? parts[reportsIdx].Trim('"') : "0";
            var eagleStr = eagleIdx != -1 && parts.Length > eagleIdx ? parts[eagleIdx].Trim('"') : "";

            if (string.IsNullOrWhiteSpace(symbol) || symbol == "N/A") continue;

            if (int.TryParse(scoreStr, out int score) && score >= 1 && score <= 3)
            {
                bool isSyndromic = syndromicStr == "1";
                int reports = int.TryParse(reportsStr, out int r) ? r : 0;
                double? eagle = double.TryParse(eagleStr, out double e) ? e : null;

                highConfidenceGenes.Add(new GeneRecord
                {
                    Symbol = symbol,
                    Score = score,
                    Syndromic = isSyndromic,
                    Reports = reports,
                    Eagle = eagle
                });
            }
        }

        var sorted = highConfidenceGenes
            .OrderBy(g => g.Score)
            .ThenByDescending(g => g.Reports)
            .ToList();

        // ——— Сохранение CSV ———
        var csvLines = new List<string> { "gene-symbol,gene-score,syndromic,number-of-reports" };
        csvLines.AddRange(sorted.Select(g => $"{g.Symbol},{g.Score},{(g.Syndromic ? 1 : 0)},{g.Reports}"));
        File.WriteAllLines(csvPath, csvLines);

        // ——— Сохранение TXT ———
        File.WriteAllLines(txtPath, sorted.Select(g => g.Symbol));

        // ——— Сохранение JSON ———
        var jsonOutput = new OutputJson
        {
            Metadata = new Metadata { TotalGenes = sorted.Count },
            Genes = sorted
        };

        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(jsonOutput, options));

        // ——— Вывод в консоль ———
        Console.WriteLine($"✅ Обработано генов: {lines.Length - 1}");
        Console.WriteLine($"✅ Высокодостоверных (score 1–3): {sorted.Count}");
        Console.WriteLine($"   • Score 1: {sorted.Count(g => g.Score == 1)}");
        Console.WriteLine($"   • Score 2: {sorted.Count(g => g.Score == 2)}");
        Console.WriteLine($"   • Score 3: {sorted.Count(g => g.Score == 3)}");
        Console.WriteLine($"   • Syndromic: {sorted.Count(g => g.Syndromic)}");
        Console.WriteLine();
        Console.WriteLine($"📁 CSV:  {csvPath}");
        Console.WriteLine($"📁 TXT:  {txtPath}");
        Console.WriteLine($"📁 JSON: {jsonPath}");
    }
}