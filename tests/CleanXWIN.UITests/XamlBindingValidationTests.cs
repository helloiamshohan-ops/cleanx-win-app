namespace CleanXWIN.UITests;

using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Xml;
using System.Xml.Linq;
using CleanXWIN.App.Views;
using Xunit;

/// <summary>
/// Static validation of the WPF markup.
/// <para>
/// A binding whose effective mode is TwoWay (or OneWayToSource) requires a writable source
/// property. When it targets a read-only property, WPF throws
/// <c>InvalidOperationException</c> while loading the view, which takes the application down at
/// startup — the exact regression reported in issue #4 for the dashboard progress bars.
/// </para>
/// <para>
/// This test reads the real XAML sources (copied next to the test assembly), resolves every
/// binding against the real view-model types and reads the real dependency-property metadata to
/// decide which bindings default to TwoWay. No WPF window is required, so it also protects views
/// that a runtime test would have to instantiate individually.
/// </para>
/// </summary>
public sealed class XamlBindingValidationTests
{
    private static readonly string SourceRoot = LocateSourceRoot();

    private static readonly XNamespace XamlNamespace = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

    private static readonly Lazy<IReadOnlyDictionary<string, ViewValidation>> AllResults =
        new(BuildAllResults, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Data context types that are assigned in code rather than by a data template.</summary>
    private static readonly Dictionary<string, Type> CodeAssignedDataContexts = new(StringComparer.Ordinal)
    {
        ["MainWindow.xaml"] = typeof(CleanXWIN.App.ViewModels.ShellViewModel),
    };

    public static IEnumerable<object[]> ViewFiles() =>
        AllResults.Value.Keys
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => new object[] { name });

    // ---------------------------------------------------------------------------------------
    // Regression guard for issue #4
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// The premise of the whole test class: WPF binds <c>RangeBase.Value</c> two-way by default,
    /// so <c>ProgressBar.Value</c> can only bind to a read-only property when the binding says
    /// <c>Mode=OneWay</c> explicitly.
    /// </summary>
    [Fact]
    public void RangeBaseValueBindsTwoWayByDefault()
    {
        var metadata = RangeBase.ValueProperty.GetMetadata(typeof(ProgressBar)) as FrameworkPropertyMetadata;
        Assert.NotNull(metadata);
        Assert.True(metadata!.BindsTwoWayByDefault, "RangeBase.Value is expected to be BindsTwoWayByDefault.");
    }

    /// <summary>Issue #4: the three dashboard progress bars must stay explicitly one-way.</summary>
    [Fact]
    public void DashboardProgressBarsAreExplicitlyOneWay()
    {
        var document = LoadView("DashboardView.xaml");
        var progressBindings = document.Descendants()
            .Where(element => element.Name.LocalName == "ProgressBar")
            .Select(element => element.Attribute("Value")?.Value)
            .Where(value => value is not null)
            .ToList();

        Assert.Equal(3, progressBindings.Count);
        foreach (var expected in new[] { "HealthScore", "DiskUsedPercent", "MemoryLoadPercent" })
        {
            var match = progressBindings.SingleOrDefault(value =>
                value!.Contains("Binding " + expected, StringComparison.Ordinal));
            Assert.True(match is not null, $"No ProgressBar.Value binding found for '{expected}'.");
            Assert.Contains("Mode=OneWay", match!, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------------------------------
    // Whole-markup validation
    // ---------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(ViewFiles))]
    public void ViewsDoNotBindTwoWayToReadOnlyProperties(string fileName)
    {
        var result = AllResults.Value[fileName];

        Assert.True(
            result.Violations.Count == 0,
            $"Two-way binding to a read-only property in {fileName}:{Environment.NewLine}" +
            string.Join(Environment.NewLine, result.Violations));
    }

    [Theory]
    [MemberData(nameof(ViewFiles))]
    public void ProgressBarValueBindingsDeclareModeOneWay(string fileName)
    {
        var result = AllResults.Value[fileName];

        Assert.True(
            result.ImplicitProgressBindings.Count == 0,
            $"ProgressBar.Value binds two-way by default; declare Mode=OneWay in {fileName}:{Environment.NewLine}" +
            string.Join(Environment.NewLine, result.ImplicitProgressBindings));
    }

    [Fact]
    public void EveryPageViewModelHasAMatchingViewFile()
    {
        var templateMap = ReadPageTemplateMap();

        Assert.Equal(16, templateMap.Count);
        foreach (var (viewName, viewModelType) in templateMap)
        {
            Assert.True(
                File.Exists(Path.Combine(SourceRoot, "Views", viewName + ".xaml")),
                $"App.xaml maps {viewModelType?.Name ?? "?"} to {viewName}, but the view file is missing.");

            Assert.True(
                typeof(DashboardView).Assembly.GetType(viewModelType?.FullName ?? string.Empty) is not null,
                $"App.xaml references view model '{viewModelType?.Name}' that does not exist.");
        }
    }

    /// <summary>
    /// Guards against the walker silently resolving nothing: the suite must actually inspect a
    /// meaningful number of two-way bindings.
    /// </summary>
    [Fact]
    public void ValidatorInspectsTheRealMarkup()
    {
        var total = AllResults.Value.Values.Sum(result => result.TwoWayBindings);

        Assert.True(total >= 25, $"Expected to inspect at least 25 two-way bindings, inspected {total}.");
    }

    // ---------------------------------------------------------------------------------------
    // Implementation
    // ---------------------------------------------------------------------------------------

    private sealed class ViewValidation
    {
        public List<string> Violations { get; } = new();

        public List<string> ImplicitProgressBindings { get; } = new();

        public int TwoWayBindings { get; set; }
    }

    private static IReadOnlyDictionary<string, ViewValidation> BuildAllResults()
    {
        var templateMap = ReadPageTemplateMap();
        var results = new Dictionary<string, ViewValidation>(StringComparer.Ordinal);
        var viewsDirectory = Path.Combine(SourceRoot, "Views");

        Assert.True(Directory.Exists(viewsDirectory), $"XAML sources were not copied to '{viewsDirectory}'.");

        foreach (var file in Directory.GetFiles(viewsDirectory, "*.xaml").OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            Type? viewModelType = null;
            if (!templateMap.TryGetValue(name[..^".xaml".Length], out viewModelType))
            {
                CodeAssignedDataContexts.TryGetValue(name, out viewModelType);
            }

            results[name] = ValidateView(LoadView(name), viewModelType, name);
        }

        return results;
    }

    /// <summary>
    /// The XAML files are copied next to the test assembly by the project file; the repository
    /// layout is used as a fallback so the validator also works from a plain build tree.
    /// </summary>
    private static string LocateSourceRoot()
    {
        var copied = Path.Combine(AppContext.BaseDirectory, "XamlSources");
        if (Directory.Exists(Path.Combine(copied, "Views")))
        {
            return copied;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "CleanXWIN.App");
            if (Directory.Exists(Path.Combine(candidate, "Views")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return copied;
    }

    private static XDocument LoadView(string fileName)
    {
        var path = Path.Combine(SourceRoot, "Views", fileName);
        using var stream = File.OpenRead(path);
        return XDocument.Load(stream, LoadOptions.SetLineInfo);
    }

    /// <summary>Reads the page view model → view mapping declared by the data templates in App.xaml.</summary>
    private static Dictionary<string, Type?> ReadPageTemplateMap()
    {
        var appXaml = Path.Combine(SourceRoot, "App.xaml");
        using var stream = File.OpenRead(appXaml);
        var document = XDocument.Load(stream);

        var assembly = typeof(CleanXWIN.App.App).Assembly;
        var map = new Dictionary<string, Type?>(StringComparer.Ordinal);

        foreach (var template in document.Descendants().Where(element => element.Name.LocalName == "DataTemplate"))
        {
            var typeAttribute = template.Attribute("DataType")?.Value
                ?? template.Attribute(XamlNamespace + "DataType")?.Value;
            if (typeAttribute is null)
            {
                continue;
            }

            var viewModelName = typeAttribute
                .Replace("{x:Type", string.Empty, StringComparison.Ordinal)
                .Replace("}", string.Empty, StringComparison.Ordinal)
                .Trim();

            var separator = viewModelName.IndexOf(':');
            if (separator >= 0)
            {
                viewModelName = viewModelName[(separator + 1)..];
            }

            var viewName = template.Elements().FirstOrDefault()?.Name.LocalName;
            if (viewName is null)
            {
                continue;
            }

            map[viewName] = assembly.GetType("CleanXWIN.App.ViewModels." + viewModelName);
        }

        return map;
    }

    private static ViewValidation ValidateView(XDocument document, Type? viewModelType, string fileName)
    {
        var validation = new ViewValidation();
        var root = document.Root;
        if (root is null)
        {
            return validation;
        }

        Walk(root, viewModelType, null, validation, fileName);
        return validation;
    }

    private static void Walk(
        XElement element,
        Type? dataContext,
        Type? itemContext,
        ViewValidation validation,
        string fileName)
    {
        foreach (var attribute in element.Attributes())
        {
            var spec = ParseBinding(attribute.Value);
            if (spec is not null)
            {
                CheckBinding(element, attribute.Name.LocalName, spec, dataContext, validation, fileName);
            }
        }

        var itemType = ResolveItemType(element, dataContext);
        var inheritedItemContext = itemType ?? itemContext;
        var isTemplateRoot = IsTemplateElement(element);

        foreach (var child in element.Elements())
        {
            if (isTemplateRoot || IsTemplateElement(child))
            {
                Walk(child, inheritedItemContext, inheritedItemContext, validation, fileName);
            }
            else
            {
                Walk(child, dataContext, inheritedItemContext, validation, fileName);
            }
        }
    }

    private static void CheckBinding(
        XElement element,
        string attributeName,
        BindingSpec spec,
        Type? dataContext,
        ViewValidation validation,
        string fileName)
    {
        var elementType = ResolveElementType(element.Name.LocalName);
        var property = elementType is null ? null : ResolveDependencyProperty(elementType, attributeName);

        if (property is null)
        {
            // Not a dependency property (Setter.Value, DataGridColumn.Binding, …): WPF does not
            // apply a two-way default here, so there is nothing to validate.
            return;
        }

        var metadata = property.GetMetadata(elementType!) as FrameworkPropertyMetadata;
        var twoWayByDefault = metadata?.BindsTwoWayByDefault ?? false;

        var effectiveTwoWay = spec.ExplicitMode switch
        {
            BindingMode.OneWay or BindingMode.OneTime => false,
            BindingMode.TwoWay or BindingMode.OneWayToSource => true,
            _ => twoWayByDefault,
        };

        var location = FormatLocation(fileName, element);

        if (element.Name.LocalName == "ProgressBar" && attributeName == "Value")
        {
            if (spec.ExplicitMode != BindingMode.OneWay)
            {
                validation.ImplicitProgressBindings.Add(
                    $"{location}: ProgressBar.Value=\"{spec.Raw}\" must declare Mode=OneWay.");
            }
        }

        if (!effectiveTwoWay)
        {
            return;
        }

        validation.TwoWayBindings++;

        if (dataContext is null || spec.Path is null || spec.HasUnknownSource)
        {
            return;
        }

        var outcome = ResolvePath(dataContext, spec.Path, out var detail);
        if (outcome == PathOutcome.ReadOnly)
        {
            validation.Violations.Add(
                $"{location}: {element.Name.LocalName}.{attributeName} binds " +
                $"{(spec.ExplicitMode is BindingMode.TwoWay or BindingMode.OneWayToSource ? "explicitly two-way" : "two-way by default")} " +
                $"to read-only '{spec.Path}' ({detail}). Add Mode=OneWay or make the property writable.");
        }
    }

    private static string FormatLocation(string fileName, XElement element)
    {
        if (element is IXmlLineInfo info && info.HasLineInfo())
        {
            return $"{fileName}({info.LineNumber},{info.LinePosition})";
        }

        return fileName;
    }

    private static bool IsTemplateElement(XElement element)
    {
        var name = element.Name.LocalName;

        return name is "DataTemplate" or "ItemTemplate" or "ContentTemplate" or "CellTemplate" or "HeaderTemplate"
            or "DataGrid.Columns"
            || name.EndsWith(".ItemTemplate", StringComparison.Ordinal)
            || name.EndsWith(".CellTemplate", StringComparison.Ordinal)
            || name.EndsWith(".ContentTemplate", StringComparison.Ordinal)
            || name.EndsWith(".HeaderTemplate", StringComparison.Ordinal);
    }

    private static Type? ResolveItemType(XElement element, Type? dataContext)
    {
        if (dataContext is null)
        {
            return null;
        }

        var itemsSource = element.Attribute("ItemsSource")?.Value;
        if (itemsSource is null)
        {
            return null;
        }

        var spec = ParseBinding(itemsSource);
        if (spec?.Path is null || spec.HasUnknownSource)
        {
            return null;
        }

        var property = ResolveProperty(dataContext, spec.Path);
        return ElementTypeOf(property?.PropertyType);
    }

    private static Type? ElementTypeOf(Type? collectionType)
    {
        if (collectionType is null)
        {
            return null;
        }

        if (collectionType.IsArray)
        {
            return collectionType.GetElementType();
        }

        if (collectionType.IsGenericType && collectionType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return collectionType.GetGenericArguments()[0];
        }

        var enumerable = collectionType
            .GetInterfaces()
            .FirstOrDefault(candidate => candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>));

        return enumerable?.GetGenericArguments()[0];
    }

    private enum PathOutcome
    {
        Unresolved,
        Writable,
        ReadOnly,
    }

    private static PropertyInfo? ResolveProperty(Type type, string path)
    {
        var current = type;
        PropertyInfo? property = null;
        foreach (var segment in path.Split('.'))
        {
            property = current.GetProperty(segment, BindingFlags.Public | BindingFlags.Instance);
            if (property is null)
            {
                return null;
            }

            current = property.PropertyType;
        }

        return property;
    }

    private static PathOutcome ResolvePath(Type rootType, string path, out string detail)
    {
        detail = string.Empty;
        var current = rootType;
        var segments = path.Split('.');

        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var property = current.GetProperty(segment, BindingFlags.Public | BindingFlags.Instance);
            if (property is null)
            {
                detail = $"property '{segment}' not found on {current.Name}";
                return PathOutcome.Unresolved;
            }

            if (property.GetMethod is not { IsPublic: true })
            {
                detail = $"property '{property.Name}' on {current.Name} has no public getter";
                return PathOutcome.ReadOnly;
            }

            if (index == segments.Length - 1)
            {
                if (property.SetMethod is not { IsPublic: true })
                {
                    detail = $"property '{property.Name}' on {current.Name} has no public setter";
                    return PathOutcome.ReadOnly;
                }

                return PathOutcome.Writable;
            }

            current = property.PropertyType;
        }

        return PathOutcome.Unresolved;
    }

    private sealed class BindingSpec
    {
        public required string Raw { get; init; }

        public string? Path { get; init; }

        public BindingMode? ExplicitMode { get; init; }

        public bool HasUnknownSource { get; init; }
    }

    private static BindingSpec? ParseBinding(string value)
    {
        if (!value.StartsWith("{Binding", StringComparison.Ordinal) || !value.EndsWith('}'))
        {
            return null;
        }

        var body = value["{Binding".Length..^1].Trim();

        var modeMatch = Regex.Match(body, @"\bMode\s*=\s*(\w+)");
        var explicitMode = modeMatch.Success && Enum.TryParse<BindingMode>(modeMatch.Groups[1].Value, out var parsed)
            ? parsed
            : (BindingMode?)null;

        var pathMatch = Regex.Match(body, @"\bPath\s*=\s*([^,}]+)");
        string? path;
        if (pathMatch.Success)
        {
            path = pathMatch.Groups[1].Value.Trim();
        }
        else
        {
            var firstToken = body.Split(',')[0].Trim();
            path = firstToken.Length > 0 && !firstToken.Contains('=', StringComparison.Ordinal)
                ? firstToken
                : null;
        }

        if (path is not null)
        {
            if (path.StartsWith("DataContext.", StringComparison.Ordinal))
            {
                path = path["DataContext.".Length..];
            }

            if (path.Length == 0
                || path.StartsWith('(')
                || path.StartsWith('/')
                || path.StartsWith('$')
                || path.Contains('['))
            {
                path = null;
            }
        }

        var hasUnknownSource = body.Contains("RelativeSource", StringComparison.Ordinal)
            || body.Contains("ElementName", StringComparison.Ordinal)
            || Regex.IsMatch(body, @"\bSource\s*=");

        return new BindingSpec
        {
            Raw = value,
            Path = path,
            ExplicitMode = explicitMode,
            HasUnknownSource = hasUnknownSource,
        };
    }

    private static readonly Dictionary<string, Type?> ElementTypes = new(StringComparer.Ordinal);

    private static Type? ResolveElementType(string localName)
    {
        lock (ElementTypes)
        {
            if (ElementTypes.TryGetValue(localName, out var cached))
            {
                return cached;
            }

            Type? found = null;
            foreach (var assembly in new[] { typeof(Control).Assembly, typeof(FrameworkElement).Assembly })
            {
                try
                {
                    found = assembly.ExportedTypes
                        .Where(type => type.Name == localName && typeof(DependencyObject).IsAssignableFrom(type))
                        .OrderBy(type => type.Namespace, StringComparer.Ordinal)
                        .FirstOrDefault();

                    if (found is not null)
                    {
                        break;
                    }
                }
                catch (ReflectionTypeLoadException)
                {
                    // A partially loadable assembly cannot host a WPF control; move on.
                }
            }

            ElementTypes[localName] = found;
            return found;
        }
    }

    private static DependencyProperty? ResolveDependencyProperty(Type elementType, string propertyName)
    {
        var field = elementType.GetField(
            propertyName + "Property",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);

        return field?.GetValue(null) as DependencyProperty;
    }
}
