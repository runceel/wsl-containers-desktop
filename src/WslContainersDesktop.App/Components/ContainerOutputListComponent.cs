using System.Globalization;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Components;

/// <summary>Presentation inputs for bounded, keyed log or shell output.</summary>
public sealed record ContainerOutputListProps(IReadOnlyList<ContainerOutputLine> Lines, string AutomationId, bool FollowTail = false,
    Func<ContainerOutputLine, string>? FormatLine = null, Action<ListView>? Configure = null);

/// <summary>Renders output without resetting the native source or taking ownership of its reader.</summary>
public sealed class ContainerOutputListComponent : Component<ContainerOutputListProps>
{
    /// <summary>Builds a native virtualized output list.</summary>
    public override Element Render() => Factories.ListView(Props.Lines,
        line => line.Sequence.ToString(CultureInfo.InvariantCulture),
        (line, _) => Factories.TextBlock(Props.FormatLine?.Invoke(line) ?? line.Text)
            .FontWeight(line.Kind == ContainerOutputKind.Standard ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold)
            .Set(text => text.TextWrapping = TextWrapping.NoWrap))
        .AutomationId(Props.AutomationId)
        .Set(list => Props.Configure?.Invoke(list))
        .OnMount(element =>
        {
            var list = (ListView)element;
            list.SelectionMode = ListViewSelectionMode.None;
            list.ItemContainerStyle = (Style)Application.Current.Resources["ContainerOutputListItemStyle"];
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollMode(list, ScrollMode.Enabled);
            if (Props.FollowTail)
                list.ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
                    "<ItemsPanelTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
                    "<ItemsStackPanel ItemsUpdatingScrollMode=\"KeepLastItemInView\" /></ItemsPanelTemplate>");
        });
}
