using ImGuiNET;

namespace KoreEngine;

partial class InspectorPanel
{
    // ---------------------------------------------------------------
    // Pickers — briques communes
    // ---------------------------------------------------------------

    // Une seule popup de sélection est ouverte à la fois : un état partagé suffit.
    static string activePopupId = "";

    static string pickerSearch = "";

    // Choix fait dans une popup, appliqué à la frame suivante : popupId → élément (null = None)
    static readonly Dictionary<string, object?> pending = new();

    static List<string>? assetFiles;

    static readonly string[] AudioExtensions = { ".wav", ".mp3", ".ogg", ".flac" };

    static readonly string[] ImageExtensions = { ".png", ".bmp" };

    static void RefreshAssetFiles() => assetFiles = ProjectPanel.GetAllProjectFiles();

    static IEnumerable<string> FilterAssets(string[] extensions, string filter) =>
        (assetFiles ?? Enumerable.Empty<string>()).Where(p =>
            extensions.Contains(Path.GetExtension(p).ToLowerInvariant()) &&
            (filter.Length == 0 || Path.GetFileName(p).ToLowerInvariant().Contains(filter)));

    static IEnumerable<GameObject> SceneObjects(string filter) =>
        (SceneManager.Current?.AllObjects ?? Enumerable.Empty<GameObject>())
            .Where(o => filter.Length == 0 || o.Name.ToLowerInvariant().Contains(filter));

    /// <summary>
    /// Ligne commune à tous les pickers : libellé à gauche ; à droite, aperçu optionnel +
    /// champ en lecture seule + bouton "•" qui ouvre la popup. Clic droit sur le champ →
    /// "Clear / None" si onClear est fourni.
    /// </summary>
    static void DrawPickerRow(string label, string display, string popupId,
        string? tooltip = null, Action? onClear = null, IntPtr preview = default, Action? onOpen = null)
    {
        float labelW = ImGui.GetContentRegionAvail().X * LabelRatio;

        ImGui.AlignTextToFramePadding();
        ImGui.Text(label);
        ImGui.SameLine(labelW);

        ImGui.BeginGroup();
        if (preview != IntPtr.Zero)
        {
            ImGui.Image(preview, new System.Numerics.Vector2(32, 32));
            ImGui.SameLine();
        }
        ImGui.SetNextItemWidth(WidthBeforeButton());
        ImGui.InputText($"##{popupId}_display", ref display, 256, ImGuiInputTextFlags.ReadOnly);
        ImGui.EndGroup();

        bool hovered = ImGui.IsItemHovered();

        if (onClear != null && ImGui.BeginPopupContextItem($"##{popupId}_ctx"))
        {
            if (ImGui.MenuItem("Clear / None")) onClear();
            ImGui.EndPopup();
        }

        if (hovered && !string.IsNullOrEmpty(tooltip)) ImGui.SetTooltip(tooltip);

        ImGui.SameLine();
        if (ImGui.Button($"•##{popupId}_btn", new System.Numerics.Vector2(PickerBtnW, 0)))
        {
            activePopupId = popupId;
            pickerSearch = "";
            onOpen?.Invoke();
            ImGui.OpenPopup(popupId);
        }
    }

    /// <summary>Squelette commun des popups : recherche, entrée "None", liste défilante.</summary>
    static void DrawPopupFrame(string popupId, System.Numerics.Vector2 size, Action onNone, Action<string> drawItems)
    {
        if (activePopupId != popupId) return;

        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        if (!ImGui.BeginPopup(popupId)) return;

        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##picker_search", ref pickerSearch, 128);
        ImGui.Separator();

        if (ImGui.Selectable("None"))
        {
            onNone();
            ImGui.CloseCurrentPopup();
        }

        ImGui.Separator();
        ImGui.BeginChild("##picker_list", System.Numerics.Vector2.Zero);
        drawItems(pickerSearch.Trim().ToLowerInvariant());
        ImGui.EndChild();
        ImGui.EndPopup();
    }

    // ---------------------------------------------------------------
    // Picker générique : T = ce qu'on cherche
    // ---------------------------------------------------------------

    /// <param name="current">Valeur actuelle (null = None).</param>
    /// <param name="name">Texte d'un élément, dans le champ et dans la liste.</param>
    /// <param name="search">Éléments qui correspondent au filtre saisi (déjà en minuscules).</param>
    /// <param name="tooltip">Infobulle d'un élément (champ et liste).</param>
    /// <param name="preview">Aperçu affiché dans le champ pour la valeur actuelle.</param>
    /// <param name="drawItems">Rendu personnalisé de la liste (ex. grille) ; reçoit les éléments et le callback de choix.</param>
    /// <param name="onOpen">Appelé à l'ouverture de la popup (ex. rescanner les fichiers).</param>
    /// <returns>La nouvelle valeur (la même qu'en entrée s'il n'y a pas eu de changement).</returns>
    static T? DrawPicker<T>(string label, string id, T? current,
        Func<T, string> name, Func<string, IEnumerable<T>> search,
        string noneLabel = "None",
        Func<T, string?>? tooltip = null,
        Func<T, IntPtr>? preview = null,
        Action<IEnumerable<T>, Action<T>>? drawItems = null,
        Action? onOpen = null,
        System.Numerics.Vector2? popupSize = null) where T : class
    {
        string popupId = $"picker_{id}";

        if (pending.Remove(popupId, out var picked))
            current = (T?)picked;

        DrawPickerRow(label,
            current != null ? name(current) : noneLabel,
            popupId,
            tooltip: current != null ? tooltip?.Invoke(current) : null,
            onClear: () => current = null,
            preview: current != null && preview != null ? preview(current) : IntPtr.Zero,
            onOpen: onOpen);

        DrawPopupFrame(popupId, popupSize ?? new System.Numerics.Vector2(260, 300),
            () => pending[popupId] = null,
            filter =>
            {
                var items = search(filter);

                void Pick(T item)
                {
                    pending[popupId] = item;
                    ImGui.CloseCurrentPopup();
                }

                if (drawItems != null) { drawItems(items, Pick); return; }

                foreach (var item in items)
                {
                    // "##" : deux éléments de même nom restent distincts pour ImGui
                    if (ImGui.Selectable($"{name(item)}##{item.GetHashCode()}")) Pick(item);
                    if (tooltip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip(item));
                }
            });

        return current;
    }

    // ---------------------------------------------------------------
    // Wrappers : un par type cherché
    // ---------------------------------------------------------------

    public static GameObject? DrawObjectField(string label, GameObject? current,
        string? id = null, string noneLabel = "None (GameObject)") =>
        DrawPicker(label, id ?? $"go_{label}", current,
            go => go.Name, SceneObjects, noneLabel);

    /// <summary>Picker de Component d'un type donné (type connu seulement à l'exécution).</summary>
    static Component? DrawComponentPicker(string label, string id, Type type, Component? current) =>
    DrawPicker(label, id, current,
        c => $"{c.GetType().Name} ({c.gameObject.Name})",
        filter => SceneObjects(filter)
            .SelectMany(o => o.Components)
            .Where(c =>
            {
                var cType = c.GetType();
                // On compare par FullName pour survivre aux changements d'AssemblyLoadContext
                return cType.FullName == type.FullName || type.IsAssignableFrom(cType);
            })
            .Where(c => filter.Length == 0 || c.GetType().Name.ToLowerInvariant().Contains(filter) || c.gameObject.Name.ToLowerInvariant().Contains(filter)),
        noneLabel: $"None ({type.Name})");

    public static T? DrawComponentField<T>(string label, T? current, string? id = null) where T : Component =>
        (T?)DrawComponentPicker(label, id ?? $"comp_{label}_{typeof(T).Name}", typeof(T), current);

    /// <summary>Picker de fichier filtré par extensions (audio, polices, …). Retourne "" pour None.</summary>
    public static string DrawAssetPathField(string label, string currentPath, string[] extensions, string id) =>
        DrawPicker(label, $"asset_{id}",
            string.IsNullOrEmpty(currentPath) ? null : currentPath,
            p => Path.GetFileName(p),
            filter => FilterAssets(extensions, filter),
            tooltip: p => p,
            onOpen: RefreshAssetFiles,
            popupSize: new System.Numerics.Vector2(280, 320)) ?? "";

    public static (IntPtr texture, string path) DrawTextureField(
        string label, IntPtr currentTexture, string currentPath, string? id = null)
    {
        string newPath = DrawPicker(label, $"tex_{id ?? label}",
            string.IsNullOrEmpty(currentPath) ? null : currentPath,
            p => Path.GetFileName(p),
            filter => FilterAssets(ImageExtensions, filter),
            tooltip: p => p,
            preview: _ => currentTexture,
            drawItems: DrawTextureGrid,
            onOpen: RefreshAssetFiles,
            popupSize: new System.Numerics.Vector2(360, 400)) ?? "";

        if (newPath != currentPath)
            currentTexture = newPath.Length == 0 ? IntPtr.Zero : TextureCache.Get(newPath);

        return (currentTexture, newPath);
    }

    static void DrawTextureGrid(IEnumerable<string> paths, Action<string> pick)
    {
        const float thumbSize = 64f;
        const float padding = 8f;
        int cols = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / (thumbSize + padding)));
        int col = 0;

        foreach (var path in paths)
        {
            IntPtr tex = TextureCache.Get(path);

            ImGui.BeginGroup();

            if (tex != IntPtr.Zero)
            {
                ImGui.Image(tex, new System.Numerics.Vector2(thumbSize, thumbSize));
            }
            else
            {
                ImGui.Dummy(new System.Numerics.Vector2(thumbSize, thumbSize));
                var pos = ImGui.GetItemRectMin();
                ImGui.GetWindowDrawList().AddRectFilled(pos,
                    new System.Numerics.Vector2(pos.X + thumbSize, pos.Y + thumbSize), 0xFF333333);
            }

            ImGui.TextUnformatted(Path.GetFileName(path));
            ImGui.EndGroup();

            if (ImGui.IsItemClicked()) pick(path);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(path);

            if (++col < cols) ImGui.SameLine();
            else col = 0;
        }
    }
}
