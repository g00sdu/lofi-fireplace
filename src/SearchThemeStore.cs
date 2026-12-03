using System;
using System.Collections.Generic;
using System.Linq;

namespace LofiFireplaceTray;

/// <summary>
/// Управление пресетами тем поиска: нормализация, миграция со старого поля SearchQueries,
/// разбор запросов через запятую и подготовка кастомных тем к экспорту/импорту.
/// </summary>
internal static class SearchThemeStore
{
    internal const int MaxThemes = 500;

    internal static SearchTheme CreateDefault() =>
        new SearchTheme
        {
            Id = AppDefaults.DefaultThemeId,
            Name = AppDefaults.DefaultThemeName,
            Queries = AppDefaults.DefaultQueries,
        };

    /// <summary>Разбивает строку запросов (через запятую, точку с запятой или перенос строки).</summary>
    internal static string[] ParseQueries(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Array.Empty<string>();
        return raw!
            .Split(new[] { ',', '\n', '\r', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(q => q.Trim())
            .Where(q => q.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Нормализует список тем в настройках и синхронизирует активную тему с SearchQueries.</summary>
    internal static void Normalize(AppSettings cfg)
    {
        var cleaned = new List<SearchTheme>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (cfg.SearchThemes != null)
        {
            foreach (var t in cfg.SearchThemes)
            {
                if (t == null)
                    continue;
                string name = (t.Name ?? "").Trim();
                string queries = NormalizeQueryString(t.Queries);
                if (name.Length == 0 || queries.Length == 0)
                    continue;

                string id = string.IsNullOrWhiteSpace(t.Id)
                    ? GenerateId()
                    : t.Id.Trim();
                while (!seenIds.Add(id))
                    id = GenerateId();

                cleaned.Add(new SearchTheme { Id = id, Name = name, Queries = queries });
            }
        }

        if (cleaned.Count == 0)
        {
            var stock = CreateDefault();
            cleaned.Add(stock);

            // Миграция: если в старом settings.json пользователь уже менял SearchQueries,
            // переносим их в отдельный кастомный пресет и делаем его активным.
            string legacy = NormalizeQueryString(cfg.SearchQueries);
            string stockNorm = NormalizeQueryString(AppDefaults.DefaultQueries);
            if (
                legacy.Length > 0
                && !string.Equals(legacy, stockNorm, StringComparison.OrdinalIgnoreCase)
            )
            {
                var migrated = new SearchTheme
                {
                    Id = "custom-migrated",
                    Name = "Мои запросы",
                    Queries = legacy,
                };
                cleaned.Add(migrated);
                cfg.ActiveSearchThemeId = migrated.Id;
            }
            else
            {
                cfg.ActiveSearchThemeId = stock.Id;
            }
        }

        cfg.SearchThemes = cleaned;

        var active =
            cleaned.FirstOrDefault(t =>
                string.Equals(t.Id, cfg.ActiveSearchThemeId, StringComparison.OrdinalIgnoreCase)
            ) ?? cleaned[0];
        cfg.ActiveSearchThemeId = active.Id;
        cfg.SearchQueries = active.Queries;
    }

    internal static SearchTheme GetActive(AppSettings cfg)
    {
        Normalize(cfg);
        return cfg.SearchThemes.First(t =>
            string.Equals(t.Id, cfg.ActiveSearchThemeId, StringComparison.OrdinalIgnoreCase)
        );
    }

    internal static string[] GetActiveQueries(AppSettings cfg)
    {
        var active = GetActive(cfg);
        var list = ParseQueries(active.Queries);
        return list.Length > 0 ? list : new[] { "fireplace lofi music" };
    }

    internal static bool Select(AppSettings cfg, string themeId)
    {
        Normalize(cfg);
        var match = cfg.SearchThemes.FirstOrDefault(t =>
            string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase)
        );
        if (match == null)
            return false;
        cfg.ActiveSearchThemeId = match.Id;
        cfg.SearchQueries = match.Queries;
        return true;
    }

    internal static SearchTheme Add(AppSettings cfg, string name, string queries, bool activate)
    {
        Normalize(cfg);
        string cleanName = (name ?? "").Trim();
        string cleanQueries = NormalizeQueryString(queries);
        if (cleanName.Length == 0)
            throw new ArgumentException("Введите название темы.");
        if (cleanQueries.Length == 0)
            throw new ArgumentException("Добавьте хотя бы один поисковый запрос через запятую.");

        var theme = new SearchTheme
        {
            Id = GenerateId(),
            Name = cleanName,
            Queries = cleanQueries,
        };
        cfg.SearchThemes.Add(theme);
        if (activate)
        {
            cfg.ActiveSearchThemeId = theme.Id;
            cfg.SearchQueries = theme.Queries;
        }
        return theme;
    }

    internal static bool Update(AppSettings cfg, string themeId, string name, string queries)
    {
        Normalize(cfg);
        var theme = cfg.SearchThemes.FirstOrDefault(t =>
            string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase)
        );
        if (theme == null)
            return false;

        string cleanName = (name ?? "").Trim();
        string cleanQueries = NormalizeQueryString(queries);
        if (cleanName.Length == 0)
            throw new ArgumentException("Введите название темы.");
        if (cleanQueries.Length == 0)
            throw new ArgumentException("Добавьте хотя бы один поисковый запрос через запятую.");

        theme.Name = cleanName;
        theme.Queries = cleanQueries;
        if (string.Equals(cfg.ActiveSearchThemeId, theme.Id, StringComparison.OrdinalIgnoreCase))
            cfg.SearchQueries = theme.Queries;
        return true;
    }

    internal static bool Delete(AppSettings cfg, string themeId)
    {
        Normalize(cfg);
        if (cfg.SearchThemes.Count <= 1)
            return false;
        int idx = cfg.SearchThemes.FindIndex(t =>
            string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase)
        );
        if (idx < 0)
            return false;

        bool wasActive = string.Equals(
            cfg.ActiveSearchThemeId,
            cfg.SearchThemes[idx].Id,
            StringComparison.OrdinalIgnoreCase
        );
        cfg.SearchThemes.RemoveAt(idx);
        if (wasActive)
        {
            var next = cfg.SearchThemes[Math.Min(idx, cfg.SearchThemes.Count - 1)];
            cfg.ActiveSearchThemeId = next.Id;
            cfg.SearchQueries = next.Queries;
        }
        return true;
    }

    /// <summary>
    /// Возвращает кастомные темы для экспорта: все пользовательские пресеты,
    /// а также стандартную тему, если пользователь её изменял.
    /// </summary>
    internal static List<SearchTheme> GetCustomThemesForExport(AppSettings cfg)
    {
        Normalize(cfg);
        string stockQueries = NormalizeQueryString(AppDefaults.DefaultQueries);
        var result = new List<SearchTheme>();
        foreach (var t in cfg.SearchThemes)
        {
            bool untouchedDefault =
                string.Equals(t.Id, AppDefaults.DefaultThemeId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Name, AppDefaults.DefaultThemeName, StringComparison.Ordinal)
                && string.Equals(
                    NormalizeQueryString(t.Queries),
                    stockQueries,
                    StringComparison.OrdinalIgnoreCase
                );
            if (!untouchedDefault)
            {
                result.Add(
                    new SearchTheme
                    {
                        Id = t.Id,
                        Name = t.Name,
                        Queries = t.Queries,
                    }
                );
            }
        }
        return result;
    }

    /// <summary>Объединяет импортированные темы с текущими без дубликатов по названию.</summary>
    internal static (int Added, int Skipped) MergeImported(
        AppSettings cfg,
        List<SearchTheme>? incoming
    )
    {
        Normalize(cfg);
        if (incoming == null || incoming.Count == 0)
            return (0, 0);

        var existingNames = new HashSet<string>(
            cfg.SearchThemes.Select(t => t.Name.Trim()),
            StringComparer.OrdinalIgnoreCase
        );
        var existingIds = new HashSet<string>(
            cfg.SearchThemes.Select(t => t.Id),
            StringComparer.OrdinalIgnoreCase
        );

        int added = 0;
        int skipped = 0;
        foreach (var item in incoming)
        {
            if (item == null || cfg.SearchThemes.Count >= MaxThemes)
            {
                skipped++;
                continue;
            }
            string name = (item.Name ?? "").Trim();
            string queries = NormalizeQueryString(item.Queries);
            if (name.Length == 0 || queries.Length == 0 || !existingNames.Add(name))
            {
                skipped++;
                continue;
            }

            string id = string.IsNullOrWhiteSpace(item.Id) ? GenerateId() : item.Id.Trim();
            while (!existingIds.Add(id))
                id = GenerateId();

            cfg.SearchThemes.Add(
                new SearchTheme
                {
                    Id = id,
                    Name = name,
                    Queries = queries,
                }
            );
            added++;
        }
        return (added, skipped);
    }

    internal static string NormalizeQueryString(string? raw)
    {
        var parts = ParseQueries(raw);
        return parts.Length == 0 ? "" : string.Join(", ", parts);
    }

    private static string GenerateId() => "theme-" + Guid.NewGuid().ToString("N").Substring(0, 10);
}
