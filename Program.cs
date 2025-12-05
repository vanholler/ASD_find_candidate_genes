internal class Program
{
    static async Task Main(string[] args)
    {
        // Требуем явного указания шага
        if (args.Length == 0)
        {
            ShowUsage();
            return;
        }

        string mode = args[0].ToLowerInvariant();

        try
        {
            switch (mode)
            {
                case "1":
                case "step1":
                case "parse":
                    Console.WriteLine("▶️ Запуск Step 1: парсинг SFARI...");
                    Step1_SfariParser.Run();
                    break;

                case "2":
                case "step2":
                case "network":
                    Console.WriteLine("▶️ Запуск Step 2: построение сети...");
                    Step2_NetworkBuilder.Run();
                    break;

                case "3":
                case "step3":
                case "filter":
                    Console.WriteLine("▶️ Запуск Step 3: фильтрация кандидатов...");
                    Step3_FilterCandidates.Run();
                    break;

                case "4":
                case "step4":
                case "check":
                    Console.WriteLine("▶️ Запуск Step 4: проверка в базе SFARI...");
                    await Step4_SfariChecker.Run();
                    break;

                case "all":
                    Console.WriteLine("▶️ Запуск всех шагов (1 → 2 → 3 → 4)...");
                    Step1_SfariParser.Run();
                    Console.WriteLine();
                    Step2_NetworkBuilder.Run();
                    Console.WriteLine();
                    Step3_FilterCandidates.Run();
                    Console.WriteLine();
                    await Step4_SfariChecker.Run();
                    break;

                case "help":
                case "-h":
                case "--help":
                case "/?":
                    ShowUsage();
                    return;

                default:
                    Console.WriteLine($"❌ Неизвестный режим: {mode}");
                    Console.WriteLine();
                    ShowUsage();
                    return;
            }

            Console.WriteLine("\n✅ Готово.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Критическая ошибка: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace?.Split('\n').FirstOrDefault());
        }
    }

    static void ShowUsage()
    {
        Console.WriteLine("Использование: genetica <шаг>");
        Console.WriteLine();
        Console.WriteLine("Доступные шаги:");
        Console.WriteLine("  1, step1, parse    - Парсинг SFARI-генов");
        Console.WriteLine("  2, step2, network   - Построение сети взаимодействий");
        Console.WriteLine("  3, step3, filter    - Фильтрация кандидатов");
        Console.WriteLine("  4, step4, check    - Проверка в базе SFARI");
        Console.WriteLine("  all                - Запустить все шаги последовательно");
        Console.WriteLine();
        Console.WriteLine("Примеры:");
        Console.WriteLine("  dotnet run 1        - Запустить только Step 1");
        Console.WriteLine("  dotnet run step2    - Запустить только Step 2");
        Console.WriteLine("  dotnet run 4        - Запустить только Step 4");
        Console.WriteLine("  dotnet run all      - Запустить все шаги");
    }
}