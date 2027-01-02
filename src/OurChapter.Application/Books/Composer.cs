using System.Globalization;
namespace OurChapter.Application.Books;

internal static class Composer
{
    // Reserve two em per line for glyph ascenders, wrapping and font fallback.
    // Page breaks preserve whole graphemes, explicit line breaks and the original text.
    internal static IEnumerable<string> Split(string text, double width, double height, double font)
    {
        var columns = Math.Max(1, (int)(width / font));
        var lines = Math.Max(1, (int)(height / (2 * font)));
        int start = 0, line = 1, used = 0;
        var iterator = StringInfo.GetTextElementEnumerator(text);
        while (iterator.MoveNext())
        {
            var i = iterator.ElementIndex;
            var newline = text[i] is '\r' or '\n';
            if (newline || used >= columns)
            {
                line++;
                used = 0;
            }
            if (line > lines && i > start)
            {
                yield return text[start..i];
                start = i;
                line = 1;
            }
            if (!newline) used += text[i] == '\t' ? 8 : 1;
        }
        if (start < text.Length) yield return text[start..];
    }

    public static Design Build(Generate r, List<Memory> selected, Dictionary<Guid, string> labels, Dictionary<Guid, Asset> photos,
        string style, string language, Palette? theme, Design? original, Guid[]? orderedPhotoIds = null)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        string? Chapter(Memory m) => r.Group switch
        {
            "year" => m.Date.Year.ToString(culture),
            "month" => m.Date.ToDateTime(TimeOnly.MinValue).ToString("MMMM yyyy", culture),
            "category" => m.Categories.Select(c => c.CategoryId).Order().Where(labels.ContainsKey).Select(id => labels[id]).FirstOrDefault(),
            "location" => m.Location is { Length: <= 200 } ? m.Location : null,
            _ => null
        };
        var size = original?.Size ?? r.Size;
        var landscape = original?.Landscape ?? r.Landscape;
        var (width, height) = size == "square" ? (900, 900) : landscape ? (1132, 800) : (800, 1132);
        var pages = new List<Canvas>();
        var colors = theme ?? new Palette("#FFFFFF", "#202020", "sans-serif");
        Element TextBox(string text, int y, int h, int point, string? field = null) =>
            new(Guid.NewGuid(), "text", 40, y, width - 80, h, 2, Text: text,
                Color: field == "date" ? colors.Accent ?? colors.Text : colors.Text,
                Font: field == "title" ? colors.HeadingFont ?? colors.Font : colors.Font,
                FontSize: point, SourceField: field);
        IEnumerable<Canvas> MakePages(Memory memory, Placement? placement = null)
        {
            var ordered = memory.Photos.OrderByDescending(p => p.AssetId == memory.Primary).ThenBy(p => p.Position).Select(p => p.AssetId).ToList();
            var seen = new List<long>();
            bool Similar(Guid id)
            {
                if (photos[id].ImageHash is not long hash) return false;
                if (seen.Any(value => System.Numerics.BitOperations.PopCount((ulong)(hash ^ value)) <= 4)) return true;
                seen.Add(hash);
                return false;
            }
            // Deprioritize similar shots without discarding distinct source photographs.
            ordered = placement == null ? ordered.OrderBy(Similar).ToList()
                : placement.Photos?.Select(a => a.Id).ToList() ?? ordered.Except(placement.Exclude ?? []).ToList();
            var chapter = Chapter(memory);
            var first = true;
            var perPage = style switch { "compact" => 6, "photoFirst" => 1, "storyFirst" => 2, _ => photos[ordered[0]].Height > photos[ordered[0]].Width ? 2 : 4 };
            var primary = photos[ordered[0]];
            var paper = size == "A5" ? 148 : 210;
            var printScale = (double)paper / Math.Min(width, height);
            var fittedDpi = 25.4 / printScale * Math.Max(primary.Width / (width - 80d), primary.Height / (height - 280d));
            if (style == "balanced" && fittedDpi < 300) perPage = 4;
            var description = memory.Description;
            var point = style == "storyFirst" ? 23 : 18;
            // Short stories can share the first photograph's page. Preserve
            // longer descriptions intact on the following text-only pages.
            var storyHeight = Math.Min(320, (height - 300) / 2);
            var inline = style != "photoFirst" && !string.IsNullOrEmpty(description) &&
                !Split(description, width - 80, storyHeight, point).Skip(1).Any();
            foreach (var group in ordered.Chunk(perPage))
            {
                var elements = new List<Element>();
                if (first)
                {
                    var title = string.Join(" ", memory.Title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    var titleSize = Math.Clamp((int)Math.Sqrt((width - 80) * 135.0 / (2.0 * title.Length)), 12, 22);
                    elements.Add(TextBox(title, 30, 150, titleSize, "title"));
                    elements.Add(TextBox(memory.Date.ToString("O"), 185, 40, 16, "date"));
                }
                var top = first ? 240 : 40;
                var bottom = height - 40;
                if (first && inline)
                {
                    bottom -= storyHeight;
                    elements.Add(TextBox(description!, bottom, storyHeight, point, "description"));
                }
                var cols = group.Length == 1 ? 1 : group.Length > 4 ? 3 : 2;
                if (group.Length == 2 && bottom - top > width * .8 &&
                    group.All(id => photos[id].Width > photos[id].Height)) cols = 1;
                var rows = (group.Length + cols - 1) / cols;
                var cellW = (width - 80) / cols;
                var cellH = (bottom - top) / rows;
                for (var i = 0; i < group.Length; i++)
                    elements.Add(new(Guid.NewGuid(), "photo", 40 + i % cols * cellW, top + i / cols * cellH,
                        cellW - 8, cellH - 8, 1, Media: group[i], SourceField: group[i] == memory.Primary ? "primary" : null));
                yield return new(Guid.NewGuid(), width, height, elements.ToArray(), chapter, colors.Background, SourceMemory: memory.Id);
                first = false;
            }
            if (!inline && !string.IsNullOrEmpty(description))
            {
                var text = description;
                foreach (var segment in Split(text, width - 80, height - 120, point))
                {
                    yield return new(Guid.NewGuid(), width, height,
                        [TextBox(segment, 40, height - 80, point, segment.Length == text.Length ? "description" : null)],
                        chapter, colors.Background, SourceMemory: memory.Id);
                }
            }
        }
        if (original == null && r.Placements != null)
        {
            var sources = selected.ToDictionary(m => m.Id);
            var coverId = r.Cover;
            void Add(Canvas page)
            {
                Require(pages.Count < 500, "book.limit", 409);
                pages.Add(page with { Schema = 2, Details = page.Details ?? new() });
            }
            foreach (var placement in r.Placements)
            {
                if (placement.Memory != null)
                {
                    foreach (var page in MakePages(sources[placement.Memory.Id], placement)) Add(page);
                }
                else foreach (var a in placement.Photos!)
                    Add(new(Guid.NewGuid(), width, height, [new(Guid.NewGuid(), "photo", 40, 40, width - 80, height - 80, 1,
                        Media: a.Id)], Background: colors.Background));
            }
            if (coverId.HasValue)
            {
                Require(pages.Count < 500, "book.limit", 409);
                pages.Insert(0, new(Guid.NewGuid(), width, height, [TextBox(r.Title, 40, 160, 36),
                    new(Guid.NewGuid(), "photo", 60, 210, width - 120, height - 280, 1, Media: coverId, Style: new(Fit: "cover"))],
                    Background: colors.Background, Schema: 2, Details: new(CoverSide: "front")));
            }
            if (!string.IsNullOrWhiteSpace(r.Dedication))
            {
                Require(pages.Count < 500, "book.limit", 409);
                pages.Insert(coverId.HasValue ? 1 : 0, new(Guid.NewGuid(), width, height,
                    [TextBox(r.Dedication, 120, height - 240, 24)], Background: colors.Background, Schema: 2, Details: new()));
            }
            return new(r.Title, pages.ToArray(), coverId, r.Theme?.ToString(), Description: r.Description,
                Dedication: r.Dedication, Size: size, Landscape: landscape, Language: language, Binding: new(language == "ar" ? "rtl" : "ltr", []));
        }
        if (original == null)
        {
            var cover = selected[0].Primary;
            pages.Add(new(Guid.NewGuid(), width, height, [
                TextBox(r.Title, 40, 200, Math.Clamp((int)Math.Sqrt((width - 80) * 90d / r.Title.Length), 12, 26)),
                new(Guid.NewGuid(), "photo", 40, 260, width - 80, height - 390, 1, Media: cover),
                TextBox($"{selected.Min(m => m.Date):yyyy-MM-dd} – {selected.Max(m => m.Date):yyyy-MM-dd}", height - 100, 60, 18)
            ], Background: colors.Background));
            // The selection is already in date or explicit manual order. A
            // translated month label is not a chronological sort key.
            IEnumerable<Memory> ordered = r.Group is "category" or "location"
                ? selected.OrderBy(Chapter, StringComparer.Ordinal) : selected;
            foreach (var memory in ordered)
                foreach (var page in MakePages(memory))
                {
                    Require(pages.Count < 500, "book.limit", 409);
                    pages.Add(page);
                }
            return new(r.Title, pages.ToArray(), cover, r.Theme?.ToString(), Size: size, Landscape: landscape, Language: language);
        }

        // Existing-book regeneration preserves original language, binding, covers, page IDs,
        // media order, annotations, locked elements, panoramas and unaffected custom work.
        if (r.Change == "cover")
        {
            var cover = r.Cover
                ?? (orderedPhotoIds is { Length: > 0 } ? orderedPhotoIds[0] : (Guid?)null)
                ?? (selected.Count > 0 ? selected[0].Primary : (Guid?)null);
            Require(cover.HasValue, "media.unavailable", 404);
            var frontIndex = Array.FindIndex(original.Pages, p => p.Details?.CoverSide == "front");
            if (frontIndex < 0 && original.Binding == null && original.Pages.Length > 0 &&
                original.Pages[0].SourceMemory == null && original.Cover != null)
                frontIndex = 0;
            if (frontIndex < 0) return original with { Cover = cover };
            var front = original.Pages[frontIndex];
            var replaced = false;
            var updatedFront = front with
            {
                Elements = front.Elements.Select(e =>
                {
                    if (e.Kind != "photo" || e.Panorama || e.Style?.Locked == true) return e;
                    if (original.Cover.HasValue && e.Media == original.Cover.Value)
                    {
                        replaced = true;
                        return e with { Media = cover };
                    }
                    return e;
                }).ToArray()
            };
            if (!replaced)
            {
                updatedFront = front with
                {
                    Elements = front.Elements.Select(e =>
                    {
                        if (!replaced && e.Kind == "photo" && !e.Panorama && e.Style?.Locked != true)
                        {
                            replaced = true;
                            return e with { Media = cover };
                        }
                        return e;
                    }).ToArray()
                };
            }
            var nextPages = (Canvas[])original.Pages.Clone();
            nextPages[frontIndex] = updatedFront;
            return original with { Cover = cover, Pages = nextPages };
        }

        // Resolve chapter scope safely: V2 uses stable ChapterId and rejects ambiguous duplicate titles.
        Guid? resolvedChapterId = null;
        if (r.Change == "chapter")
        {
            if (original.Binding != null)
            {
                if (r.ChapterId.HasValue)
                {
                    Require(original.Binding.Chapters.Any(c => c.Id == r.ChapterId.Value), "missing", 404);
                    resolvedChapterId = r.ChapterId.Value;
                }
                else
                {
                    var matching = original.Binding.Chapters.Where(c => string.Equals(c.Title, r.Chapter, StringComparison.Ordinal)).ToArray();
                    Require(matching.Length <= 1, "chapter.ambiguous", 409);
                    if (matching.Length == 1) resolvedChapterId = matching[0].Id;
                    else Require(original.Pages.Any(p => p.Details?.ChapterId == null && p.Chapter == r.Chapter), "missing", 404);
                }
                if (resolvedChapterId.HasValue)
                    Require(original.Pages.Any(p => p.Details?.ChapterId == resolvedChapterId.Value), "book.state", 409);
            }
            else
            {
                Require(!r.ChapterId.HasValue, "missing", 404);
            }
        }

        var photoPool = orderedPhotoIds is { Length: > 0 }
            ? orderedPhotoIds
            : selected.SelectMany(m => m.Photos.OrderByDescending(p => p.AssetId == m.Primary).ThenBy(p => p.Position).Select(p => p.AssetId))
                .Distinct().ToArray();

        var affected = false;
        foreach (var page in original.Pages)
        {
            var match = r.Change switch
            {
                "page" or "photos" => page.Id == r.Page,
                "chapter" => resolvedChapterId.HasValue
                    ? page.Details?.ChapterId == resolvedChapterId.Value
                    : page.Chapter == r.Chapter && page.Details?.ChapterId == null,
                "layout" => page.Details?.CoverSide == null,
                "theme" => true,
                _ => false
            };
            if (!match)
            {
                pages.Add(page);
                continue;
            }
            affected = true;
            if (r.Change == "theme")
            {
                pages.Add(page with
                {
                    Background = colors.Background,
                    Elements = page.Elements.Select(e => e.Kind is "text" or "date" && e.Style?.Locked != true
                        ? e with { Font = colors.Font, Color = colors.Text } : e).ToArray()
                });
            }
            else if (r.Change == "photos")
            {
                Require(photoPool.Length > 0, "media.unavailable", 404);
                var index = 0;
                pages.Add(page with
                {
                    Elements = page.Elements.Select(e => e.Kind == "photo" && !e.Panorama && e.Style?.Locked != true
                        ? e with { Media = photoPool[index++ % photoPool.Length], SourceField = null } : e).ToArray()
                });
                Require(index != 0, "media.unavailable", 409);
            }
            else
            {
                // Reflow unlocked non-panorama photo/text/date elements while preserving IDs,
                // links, notes, audio, video, QR codes, locked elements, panoramas and spread alignment.
                var movable = page.Elements.Where(e => !e.Panorama && e.Style?.Locked != true && e.Kind is "photo" or "text" or "date").ToArray();
                var cols = style switch
                {
                    "compact" when movable.Length > 1 => 2,
                    "balanced" when movable.Length > 3 => 2,
                    _ => 1
                };
                var margin = style == "photoFirst" ? 0.03 : style == "storyFirst" ? 0.07 : 0.05;
                var usableW = page.Width * (1 - 2 * margin);
                var usableH = page.Height * (1 - 2 * margin);
                var rows = Math.Max(1, (movable.Length + cols - 1) / cols);
                var w = usableW / cols;
                var h = usableH / rows;
                var index = 0;
                pages.Add(page with
                {
                    Elements = page.Elements.Select(e =>
                    {
                        if (!movable.Contains(e)) return e;
                        var i = index++;
                        return e with
                        {
                            X = page.Width * margin + i % cols * w,
                            Y = page.Height * margin + i / cols * h,
                            Width = w * .95,
                            Height = h * .95
                        };
                    }).ToArray()
                });
            }
        }
        Require(affected, "missing", 404);
        return original with { Pages = pages.ToArray(), Theme = r.Change == "theme" ? r.Theme?.ToString() : original.Theme };
    }
}
