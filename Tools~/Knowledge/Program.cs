using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MToolKit.Knowledge.Tooling;

namespace MToolKit.Knowledge.Cli
{
    internal static class Program
    {
        private const string Usage = "Knowledge commands\n" +
            "  compile <sources> <package> [--inventory <file>]\n" +
            "  validate-source <sources> [--inventory <file>]\n" +
            "  validate-package <package> [--inventory <file>]\n" +
            "  inventory <sources-or-package> [--inventory <file>]\n" +
            "  check <sources> <package> [--inventory <file>]\n" +
            "  scaffold <inventory> <sources> [--write]";

        public static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception error) when (error is FormatException || error is InvalidDataException || error is KnowledgeCatalogException)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                Console.Error.WriteLine(error.Message);
                return 2;
            }
        }

        private static int Run(string[] args)
        {
            if (args.Length == 0 || (args.Length == 1 && args[0] == "--help"))
            {
                Console.WriteLine(Usage);
                return args.Length == 0 ? 2 : 0;
            }

            if (args[0] == "scaffold")
                return Scaffold(args);

            var positional = new List<string>();
            string inventoryPath = null;
            for (var index = 1; index < args.Length; index++)
            {
                var argument = args[index];
                if (argument == "--inventory" && inventoryPath == null && index + 1 < args.Length)
                    inventoryPath = args[++index];
                else if (argument.StartsWith("--", StringComparison.Ordinal))
                    return InvalidUsage();
                else
                    positional.Add(argument);
            }

            var command = args[0];
            var expected = command switch
            {
                "compile" or "check" => 2,
                "validate-source" or "validate-package" or "inventory" => 1,
                _ => 0
            };
            if (expected == 0 || positional.Count != expected)
                return InvalidUsage();

            var inventory = inventoryPath == null ? null : KnowledgeFiles.ReadInventory(inventoryPath);
            var usePackage = command == "validate-package" || (command == "inventory" && !Directory.Exists(positional[0]));
            var analysis = usePackage ? KnowledgeFiles.ValidatePackage(positional[0], inventory)
                : KnowledgeFiles.ValidateSource(positional[0], inventory);
            foreach (var item in analysis.Diagnostics)
                Console.Error.WriteLine(item);

            if (command == "inventory" && analysis.Package != null)
                PrintInventory(analysis);

            if (!analysis.IsValid)
                return 1;

            if (command == "compile")
            {
                KnowledgeFiles.WritePackage(analysis.Package, positional[1]);
                Console.WriteLine($"Compiled {analysis.Entries.Count(entry => entry.Authored)} Knowledge entries.");
            }

            if (command == "check" && !KnowledgeFiles.IsCurrent(analysis.Package, positional[1]))
            {
                Console.Error.WriteLine($"Stale compiled Knowledge output '{positional[1]}'.");
                return 1;
            }

            return 0;
        }

        private static int Scaffold(string[] args)
        {
            var write = args.Length == 4 && args[3] == "--write";
            if (args.Length != 3 && !write)
                return InvalidUsage();

            var inventory = KnowledgeFiles.ReadInventory(args[1]);
            var plan = KnowledgeFiles.PlanScaffold(args[2], inventory);
            if (write)
            {
                foreach (var path in KnowledgeFiles.WriteScaffold(plan))
                    Console.WriteLine($"Created {path}");
            }
            else
            {
                foreach (var item in plan)
                    Console.WriteLine($"Would create {item.Path} for {item.EntryId}");
            }

            return 0;
        }

        private static void PrintInventory(KnowledgeAnalysis analysis)
        {
            Console.WriteLine("Entries");
            foreach (var row in analysis.Entries)
            {
                var locales = string.Join(", ", row.Locales.Select(locale => locale.Length == 0 ? "neutral" : locale));
                Console.WriteLine($"{row.Id}\t{row.Category}\tauthored={row.Authored}\tgenerated={row.Generated}" +
                    $"\torphaned={row.Orphaned}\tlocales={locales}\tmissing={string.Join(", ", row.MissingLocales)}");
            }

            Console.WriteLine("Categories");
            foreach (var row in analysis.Categories)
            {
                Console.WriteLine(FormattableString.Invariant(
                    $"{row.Category}\tentries={row.Entries}\tentities={row.Entities}\tauthored={row.Authored}\tgenerated-only={row.GeneratedOnly}\torphaned={row.Orphaned}"));
            }

            Console.WriteLine("Media keys");
            foreach (var key in analysis.MediaKeys)
                Console.WriteLine(key);

            Console.WriteLine("Resolver keys");
            foreach (var key in analysis.ResolverKeys)
                Console.WriteLine(key);
        }

        private static int InvalidUsage()
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
    }
}
