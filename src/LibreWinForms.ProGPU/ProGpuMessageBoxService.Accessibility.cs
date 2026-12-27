// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using ProGPU.Backend;
using OpenAvalon.Dialogs;
using OpenAvalon.Dialogs.Hosting;

namespace LibreWinForms.ProGPU;

public sealed partial class ProGpuMessageBoxService
{
    // What a screen reader finds in a dialog. The window connects it as it does for a form.
    private sealed partial class Host : ICocoaAccessibilitySource
    {
        private IReadOnlyList<DialogSemanticNode> _nodes = [];
        private string[] _nodeIds = [];
        private DialogPage? _nodePage;
        private int _pageNumber;
        private Action<string, CocoaAccessibilityNotification>? _accessibilitySink;

        public long Revision { get; private set; }

        public void SetNotificationSink(Action<string, CocoaAccessibilityNotification>? sink) => _accessibilitySink = sink;

        public void PublishAccessibility(IDialogWindow window, IReadOnlyList<DialogSemanticNode> nodes)
        {
            // An animation publishes for each of its frames.
            if (ReferenceEquals(_nodePage, Session.Page) && _nodes.SequenceEqual(nodes)) return;
            if (!ReferenceEquals(_nodePage, Session.Page))
            {
                _nodePage = Session.Page;
                _pageNumber++;
            }

            (IReadOnlyList<DialogSemanticNode> before, string[] idsBefore) = (_nodes, _nodeIds);
            _nodes = nodes;
            _nodeIds = CreateIds(nodes);
            Revision++;
            if (_accessibilitySink is { } sink) Notify(sink, before, idsBefore);
        }

        // The number of an element changes when the details are shown; its place among those of its kind does not.
        private string[] CreateIds(IReadOnlyList<DialogSemanticNode> nodes)
        {
            Dictionary<DialogRole, int> counts = [];
            string[] ids = new string[nodes.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                DialogRole role = nodes[i].Role;
                int count = counts.GetValueOrDefault(role);
                counts[role] = count + 1;
                ids[i] = string.Create(CultureInfo.InvariantCulture, $"dialog{_pageNumber}-{role}-{count}");
            }

            return ids;
        }

        private void Notify(
            Action<string, CocoaAccessibilityNotification> sink, IReadOnlyList<DialogSemanticNode> before, string[] idsBefore)
        {
            (IReadOnlyList<DialogSemanticNode> nodes, string[] ids) = (_nodes, _nodeIds);
            if (ids.Length != 0 && !ids.SequenceEqual(idsBefore)) sink(ids[0], CocoaAccessibilityNotification.LayoutChanged);
            for (int i = 0; i < ids.Length; i++)
            {
                int old = Array.IndexOf(idsBefore, ids[i]);
                DialogSemanticNode node = nodes[i];
                if (old >= 0 && (GetValue(node) != GetValue(before[old]) || node.Name != before[old].Name))
                {
                    sink(ids[i], CocoaAccessibilityNotification.ValueChanged);
                }

                if (node.State.HasFlag(DialogSemanticState.Focused)
                    && (old < 0 || !before[old].State.HasFlag(DialogSemanticState.Focused)))
                {
                    sink(ids[i], CocoaAccessibilityNotification.FocusedElementChanged);
                }
            }
        }

        public IReadOnlyList<CocoaAccessibilityNode> CreateNodes()
        {
            CocoaAccessibilityNode[] result = new CocoaAccessibilityNode[_nodes.Count];
            for (int i = 0; i < result.Length; i++)
            {
                DialogSemanticNode node = _nodes[i];
                result[i] = new CocoaAccessibilityNode(
                    _nodeIds[i],
                    ParentId: null,
                    node.Role switch
                    {
                        DialogRole.Text => CocoaAccessibilityRole.StaticText,
                        DialogRole.Heading => CocoaAccessibilityRole.Header,
                        DialogRole.RadioButton => CocoaAccessibilityRole.RadioButton,
                        DialogRole.CheckBox => CocoaAccessibilityRole.CheckBox,
                        DialogRole.Expander => CocoaAccessibilityRole.DisclosureTriangle,
                        DialogRole.Link => CocoaAccessibilityRole.Link,
                        DialogRole.ProgressBar => CocoaAccessibilityRole.ProgressBar,
                        _ => CocoaAccessibilityRole.Button,
                    },
                    string.IsNullOrEmpty(node.Name) ? null : node.Name,
                    GetValue(node),
                    new CocoaAccessibilityFrame(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, node.Bounds.Height),
                    Enabled: node.State.HasFlag(DialogSemanticState.Enabled),
                    IsFocused: node.State.HasFlag(DialogSemanticState.Focused),
                    HelpText: string.IsNullOrEmpty(node.Description) ? null : node.Description,
                    HeadingLevel: node.Role == DialogRole.Heading ? 1 : 0,
                    IsFocusable: node.State.HasFlag(DialogSemanticState.Focusable),
                    IsExpanded: node.Role == DialogRole.Expander ? node.State.HasFlag(DialogSemanticState.Expanded) : null);
            }

            return result;
        }

        // The words and numbers are those of the controls of a form.
        private static string? GetValue(DialogSemanticNode node) => node.Role switch
        {
            DialogRole.RadioButton or DialogRole.CheckBox => node.State.HasFlag(DialogSemanticState.Checked) ? "on" : "off",
            DialogRole.ProgressBar when node.Value is { } value => MathF.Round(value * 100).ToString(CultureInfo.CurrentCulture),
            _ => null,
        };

        public bool PerformPress(string id)
        {
            if (Find(id) is not { Id: >= 0 } node || !node.State.HasFlag(DialogSemanticState.Enabled)) return false;
            // The program can answer with another dialog, for which the reader must not wait.
            service._dispatcher.Post(() =>
            {
                if (Find(id) is { Id: >= 0 } current) Session.Invoke(current.Id);
            });
            return true;
        }

        public bool TryRequestFocus(string id) => Find(id) is { Id: >= 0 } node && Session.SetFocus(node.Id);

        public bool TrySetExpanded(string id, bool expanded)
            => Find(id) is { Role: DialogRole.Expander } node
                && (node.State.HasFlag(DialogSemanticState.Expanded) == expanded || PerformPress(id));

        private DialogSemanticNode? Find(string id)
        {
            int index = Array.IndexOf(_nodeIds, id);
            return index >= 0 && Session.IsOpen ? _nodes[index] : null;
        }
    }
}
