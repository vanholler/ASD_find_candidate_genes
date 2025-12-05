using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CsvHelper;
using CsvHelper.Configuration;
using QuikGraph;

public static class Step2_NetworkBuilder
{
    private class CandidateRecord
    {
        public string Gene { get; set; } = string.Empty;
        public int AutismConnections { get; set; }
        public double AvgScore { get; set; }
        public List<string> ConnectedTo { get; set; } = new();
    }

    public static void Run()
    {
        try
        {
            const string inputDir = "inputFiles/2step";
            const string outputDir = "inputFiles/3step";
            
            // Создаём выходные папки, если их нет
            Directory.CreateDirectory(outputDir);
            
            Console.WriteLine("🔍 Загрузка SFARI-генов...");
            // Результаты Step1 находятся в той же папке, где входные файлы Step2
            string sfariGenesPath = Path.Combine(inputDir, "sfari_symbols_high_confidence.txt");
            if (!File.Exists(sfariGenesPath))
            { Console.WriteLine($"❌ {sfariGenesPath} не найден"); return; }

            var autismGenes = new HashSet<string>(
                File.ReadAllLines(sfariGenesPath)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
            );
            Console.WriteLine($"✅ {autismGenes.Count} аутизм-генов.");

            Console.WriteLine("🔄 Загрузка aliases...");
            string aliasesPath = Path.Combine(inputDir, "9606.protein.aliases.v12.0.txt");
            if (!File.Exists(aliasesPath))
            { Console.WriteLine($"❌ {aliasesPath} не найден"); return; }

            var aliasMap = new Dictionary<string, string>();
            foreach (var line in File.ReadLines(aliasesPath, Encoding.UTF8).Skip(1))
            {
                var p = line.Trim('\r', '\n').Split('\t');
                if (p.Length < 2) continue;
                string id = p[0], alias = p[1], src = p.Length > 2 ? p[2] : "";
                if (src is "HGNC" or "Ensembl_HGNC" or "Gene_Name")
                    aliasMap[id] = alias;
            }
            Console.WriteLine($"✅ {aliasMap.Count} маппингов.");

            // === Чтение заголовка с поддержкой пробелов и BOM ===
            Console.WriteLine("🔗 Анализ файла связей...");
            string linksPath = Path.Combine(inputDir, "9606.protein.links.detailed.v12.0.txt");
            if (!File.Exists(linksPath))
            { Console.WriteLine($"❌ {linksPath} не найден"); return; }

            string firstLine;
            using (var reader = new StreamReader(linksPath, Encoding.UTF8))
            {
                firstLine = reader.ReadLine() ?? "";
            }

            // Разделение по ПРОБЕЛАМ, удаляя пустые
            var headers = firstLine
                .Trim('\r', '\n')
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(h => h.TrimStart('\uFEFF')) // BOM
                .ToArray();

            Console.WriteLine($"📄 Заголовок: {headers.Length} колонок");
            for (int i = 0; i < Math.Min(headers.Length, headers.Length); i++)
                Console.WriteLine($"  [{i,2}] '{headers[i]}'");

            // Поиск combined_score (с fallback)
            int scoreIdx = -1;
            for (int i = 0; i < headers.Length; i++)
            {
                if (headers[i].Equals("combined_score", StringComparison.OrdinalIgnoreCase))
                {
                    scoreIdx = i;
                    Console.WriteLine($"✅ combined_score найден на позиции {scoreIdx}.");
                    break;
                }
            }

            if (scoreIdx == -1 && headers.Length > 0)
            {
                scoreIdx = headers.Length - 1;
                Console.WriteLine($"⚠️ combined_score не найден — используем последнюю колонку: '{headers[^1]}'.");
            }

            if (scoreIdx == -1)
            { Console.WriteLine("❌ Не удалось определить колонку с оценкой."); return; }

            // === Построение графа ===
            var graph = new AdjacencyGraph<string, Edge<string>>();
            // Словарь для хранения score связей: ключ = "gene1|gene2" (нормализованный)
            var edgeScores = new Dictionary<string, int>();
            long lineNum = 0;
            long edgeCount = 0;

            foreach (var line in File.ReadLines(linksPath, Encoding.UTF8).Skip(1))
            {
                lineNum++;
                var p = line
                    .Trim('\r', '\n')
                    .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (p.Length <= scoreIdx) continue;

                string prot1 = p[0];
                string prot2 = p[1];
                string scoreStr = p[scoreIdx].Trim();

                if (!int.TryParse(scoreStr, out int score) || score < 700) continue;
                if (!aliasMap.TryGetValue(prot1, out string g1) || !aliasMap.TryGetValue(prot2, out string g2)) continue;
                if (string.IsNullOrEmpty(g1) || string.IsNullOrEmpty(g2) || g1 == g2) continue;

                // Нормализуем ключ (меньший ген первым для консистентности)
                string edgeKey = g1.CompareTo(g2) < 0 ? $"{g1}|{g2}" : $"{g2}|{g1}";
                edgeScores[edgeKey] = score;

                if (!graph.Vertices.Contains(g1)) graph.AddVertex(g1);
                if (!graph.Vertices.Contains(g2)) graph.AddVertex(g2);
                graph.AddEdge(new Edge<string>(g1, g2));
                edgeCount++;

                if (edgeCount % 1000000 == 0)
                    Console.WriteLine($"   {edgeCount:N0} рёбер...");
            }

            Console.WriteLine($"✅ Граф построен: {graph.VertexCount:N0} вершин, {graph.EdgeCount:N0} рёбер.");

            // === Поиск кандидатов (оптимизированный обход через граф) ===
            var scores = new Dictionary<string, (int count, List<string> conn, List<int> scoreList)>();

            // Создаём индекс рёбер по вершинам для быстрого поиска
            var edgesByVertex = new Dictionary<string, List<Edge<string>>>();
            foreach (var edge in graph.Edges)
            {
                if (!edgesByVertex.ContainsKey(edge.Source))
                    edgesByVertex[edge.Source] = new List<Edge<string>>();
                if (!edgesByVertex.ContainsKey(edge.Target))
                    edgesByVertex[edge.Target] = new List<Edge<string>>();
                edgesByVertex[edge.Source].Add(edge);
                edgesByVertex[edge.Target].Add(edge);
            }

            foreach (string ag in autismGenes)
            {
                if (!edgesByVertex.ContainsKey(ag)) continue;

                // Получаем соседей только для текущего аутизм-гена
                var neighbors = new HashSet<string>();
                foreach (var edge in edgesByVertex[ag])
                {
                    string nb = edge.Source == ag ? edge.Target : edge.Source;
                    if (nb != ag && !autismGenes.Contains(nb))
                        neighbors.Add(nb);
                }

                foreach (string nb in neighbors)
                {
                    if (!scores.ContainsKey(nb))
                        scores[nb] = (0, new List<string>(), new List<int>());

                    var cur = scores[nb];
                    if (!cur.conn.Contains(ag))
                    {
                        // Получаем score для этой связи
                        string edgeKey = ag.CompareTo(nb) < 0 ? $"{ag}|{nb}" : $"{nb}|{ag}";
                        int connectionScore = edgeScores.TryGetValue(edgeKey, out int s) ? s : 700;

                        cur.conn.Add(ag);
                        cur.scoreList.Add(connectionScore);
                        scores[nb] = (cur.count + 1, cur.conn, cur.scoreList);
                    }
                }
            }

            // === Ранжирование ===
            var ranked = scores
                .Select(kvp => new CandidateRecord
                {
                    Gene = kvp.Key,
                    AutismConnections = kvp.Value.count,
                    AvgScore = kvp.Value.scoreList.Count > 0 
                        ? kvp.Value.scoreList.Average() 
                        : 700.0,
                    ConnectedTo = kvp.Value.conn.Distinct().OrderBy(x => x).ToList()
                })
                .OrderByDescending(x => x.AutismConnections)
                .ThenByDescending(x => x.AvgScore)
                .Take(100)
                .ToList();

            // === Экспорт ===
            string csvOutputPath = Path.Combine(outputDir, "candidate_genes.csv");
            using (var w = new StreamWriter(csvOutputPath))
            using (var csv = new CsvWriter(w, new CsvConfiguration(CultureInfo.InvariantCulture)))
            {
                csv.WriteHeader<CandidateRecord>(); csv.NextRecord();
                foreach (var r in ranked)
                {
                    csv.WriteField(r.Gene);
                    csv.WriteField(r.AutismConnections);
                    csv.WriteField(r.AvgScore.ToString("F0"));
                    csv.WriteField(string.Join(";", r.ConnectedTo));
                    csv.NextRecord();
                }
            }

            string jsonOutputPath = Path.Combine(outputDir, "candidate_genes.json");
            var json = JsonSerializer.Serialize(
                ranked,
                typeof(List<CandidateRecord>),
                new JsonSerializerOptions { WriteIndented = true }
            );
            File.WriteAllText(jsonOutputPath, json);

            // === Вывод ===
            Console.WriteLine($"\n🏆 Найдено {scores.Count:N0} новых кандидатов.");
            Console.WriteLine("🔝 Топ-10:");
            for (int i = 0; i < Math.Min(10, ranked.Count); i++)
            {
                var c = ranked[i];
                string conn = string.Join(", ", c.ConnectedTo.Take(3));
                if (c.ConnectedTo.Count > 3) conn += ", ...";
                Console.WriteLine($"{i + 1,2}. {c.Gene,-15} → {c.AutismConnections,2} связей ({conn})");
            }

            Console.WriteLine($"\n📁 Результаты:");
            Console.WriteLine($"   • {csvOutputPath}");
            Console.WriteLine($"   • {jsonOutputPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ {ex.GetType()}: {ex.Message}");
            Console.WriteLine($"   {ex.StackTrace?.Substring(0, Math.Min(500, ex.StackTrace.Length))}...");
        }
    }
}