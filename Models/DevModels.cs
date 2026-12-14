using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PurgeWin.Theme;
using PurgeWin.Utilities;
using PurgeWin.Services;

namespace PurgeWin.Models;

public enum DevSectionKind { GlobalCache, AndroidAvd, ProjectArtifact, OrphanWorktree, ToolVersion }
public enum DevReview { None, Recent, LargeBuild, Incomplete, Custom }

/// One row in Dev Tools (global cache, Android emulator, project artifact, or
/// orphaned AI worktree). Represents a developer cache, build artifact, Android AVD, or AI worktree.
public sealed partial class DevItem : ObservableObject
{
    public required string Id { get; init; }
    private string _titleFr = "";
    private string _explanationFr = "";
    public required string Title { get => Loc.T(_titleFr, TitleEn ?? _titleFr); init => _titleFr = value; }
    public string? TitleEn { get; init; }
    public required string Subtitle { get; init; }
    public required string Explanation { get => Loc.T(_explanationFr, ExplanationEn ?? _explanationFr); init => _explanationFr = value; }
    public string? ExplanationEn { get; init; }
    public required IReadOnlyList<string> Paths { get; init; }
    public required long Bytes { get; init; }
    public required DateTime LastModified { get; init; }
    public required SafetyLevel Level { get; init; }
    public required DevSectionKind Section { get; init; }
    public DevReview Review { get; init; }
    public string? Icon { get; init; }
    public string? ProjectRoot { get; init; }
    public string? ReinstallHint { get; init; }
    public GitWorktreeState GitState { get; init; } = GitWorktreeState.Clean;

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public bool IsSafe => Level == SafetyLevel.Safe;
    public bool CanSelect => Section != DevSectionKind.ToolVersion &&
        (Section != DevSectionKind.OrphanWorktree || GitState == GitWorktreeState.Clean);
    public string SizeText => ByteFormatter.Format(Bytes);
    public string SafetyText => Section == DevSectionKind.ToolVersion
        ? Loc.T("Lecture seule", "Read only") : GitState switch
    {
        GitWorktreeState.Registered => Loc.T("Worktree Git actif · protégé", "Registered Git worktree · protected"),
        GitWorktreeState.Locked => Loc.T("Verrou Git · protégé", "Git lock · protected"),
        GitWorktreeState.Dirty => Loc.T("Modifications Git · protégé", "Git changes · protected"),
        GitWorktreeState.Unknown => Loc.T("État Git inconnu · protégé", "Unknown Git state · protected"),
        _ => Level.DisplayName(),
    };

    public string SectionBadge => Section switch
    {
        DevSectionKind.GlobalCache => Loc.T("Cache global", "Global cache"),
        DevSectionKind.AndroidAvd => Loc.T("Émulateur Android", "Android Emulator"),
        DevSectionKind.ProjectArtifact => Review switch
        {
            DevReview.Recent => Loc.T("Projet récent", "Recent project"),
            DevReview.LargeBuild => Loc.T("Build récent ≥ 100 Mo", "Recent build ≥ 100 MB"),
            DevReview.Custom => Loc.T("Dossier ajouté", "Added folder"),
            DevReview.Incomplete => Loc.T("Activité incertaine", "Activity uncertain"),
            _ => Loc.T("Projet de dev", "Dev project")
        },
        DevSectionKind.OrphanWorktree => Loc.T("Worktree IA", "AI worktree"),
        DevSectionKind.ToolVersion => Loc.T("Ancienne version", "Older version"),
        _ => Loc.T("Outil de dev", "Dev tool"),
    };
    public string RevealHint => Loc.T("Afficher dans l'Explorateur", "Show in File Explorer");
    public string ExcludeHint => Loc.T("Exclure des analyses", "Exclude from scans");

    private string? ResolvedIconFile => Services.BrandIconResolver.Resolve(Icon);

    public bool HasIcon => ResolvedIconFile is not null;
    public ImageSource? IconSource => ResolvedIconFile is { } f ? new BitmapImage(new Uri(f)) : null;
    public Visibility IconVisibility => HasIcon ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FallbackIconVisibility => HasIcon ? Visibility.Collapsed : Visibility.Visible;
    public Brush BadgeBgBrush => ThemeBrushes.Get(!CanSelect ? "StatusDangerFill" : IsSafe ? "StatusSafeFill" : "StatusCheckFill");
    public Brush BadgeFgBrush => ThemeBrushes.Get(!CanSelect ? "StatusDangerText" : IsSafe ? "StatusSafeText" : "StatusCheckText");
    public string ArtifactName => ProjectRoot == null ? Title : Path.GetRelativePath(ProjectRoot, PrimaryPath);
    public string PrimaryPath => Paths.Count > 0 ? Paths[0] : "";

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Explanation));
        OnPropertyChanged(nameof(SafetyText));
        OnPropertyChanged(nameof(SectionBadge));
        OnPropertyChanged(nameof(RevealHint));
        OnPropertyChanged(nameof(ExcludeHint));
        OnPropertyChanged(nameof(SizeText));
    }
}

/// View-only projection. The store and deletion pipeline always receive the
/// individual scan rows. A project header only represents visible artifacts.
public sealed partial class DevCard : ObservableObject, IDisposable
{
    private readonly DevItem[] _members;
    private bool _expanded;
    public DevItem Item { get; }
    public bool CanExpand => _members.Length > 1;
    public Visibility ToggleVisibility => CanExpand ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ChildrenVisibility => _expanded ? Visibility.Visible : Visibility.Collapsed;
    public DevItem[] Children => _expanded ? _members : [];
    public string ToggleGlyph => _expanded ? "\uE70E" : "\uE70D";
    public string ToggleHint => _expanded ? Loc.T("Replier le projet", "Collapse project")
        : Loc.T("Afficher les dossiers", "Show folders");
    public string ExcludePath => Item.ProjectRoot ?? Item.PrimaryPath;
    public string ExcludeHint => Item.ProjectRoot == null ? Item.ExcludeHint
        : Loc.T("Exclure ce projet des analyses", "Exclude project from scans");
    public bool? Checked
    {
        get
        {
            int count = _members.Count(i => i.IsSelected);
            if (count == 0) return false;
            return count == _members.Length ? true : null;
        }
    }

    public DevCard(DevItem[] members, bool expanded)
    {
        _members = members;
        var first = members[0];
        _expanded = CanExpand && expanded;
        if (!CanExpand) Item = first;
        else
        {
            string root = first.ProjectRoot!;
            var summary = string.Join(" · ", members.Select(i => Path.GetRelativePath(root, i.PrimaryPath)));
            Item = new DevItem
            {
                Id = "project:" + root, Title = Path.GetFileName(root), Subtitle = root, ProjectRoot = root,
                Explanation = $"{members.Length} dossiers · {summary}", ExplanationEn = $"{members.Length} folders · {summary}",
                Paths = [root], Bytes = members.Sum(i => i.Bytes), LastModified = members.Max(i => i.LastModified),
                Level = members.All(i => i.IsSafe) ? SafetyLevel.Safe : SafetyLevel.Medium,
                Review = members.FirstOrDefault(i => i.Review != DevReview.None)?.Review ?? DevReview.None,
                Section = DevSectionKind.ProjectArtifact, Icon = first.Icon
            };
        }
        foreach (var member in members) member.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevItem.IsSelected)) OnPropertyChanged(nameof(Checked));
    }

    public void ToggleSelection()
    {
        bool select = Checked != true;
        foreach (var member in _members)
            if (member.CanSelect) member.IsSelected = select;
    }

    public void SetExpanded(bool value)
    {
        _expanded = value && CanExpand;
        OnPropertyChanged(nameof(Children));
        OnPropertyChanged(nameof(ChildrenVisibility));
        OnPropertyChanged(nameof(ToggleGlyph));
        OnPropertyChanged(nameof(ToggleHint));
    }

    public void RefreshLanguage()
    {
        if (CanExpand) Item.RefreshLocalizedText();
        OnPropertyChanged(nameof(ExcludeHint));
        OnPropertyChanged(nameof(ToggleHint));
    }

    public void Dispose()
    {
        foreach (var member in _members) member.PropertyChanged -= OnChanged;
    }
}
