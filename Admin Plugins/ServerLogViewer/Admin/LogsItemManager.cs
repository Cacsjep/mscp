using System.Collections.Generic;
using System.Windows.Forms;
using VideoOS.Platform;
using VideoOS.Platform.Admin;
using ServerLogViewer.Victoria;

namespace ServerLogViewer.Admin
{
    // Backs one log type node (ItemsAllowed.None). The Management Client never asks
    // for items; clicking the node shows GenerateOverviewUserControl in the full
    // detail pane, which is where the log viewer for that type lives.
    public class LogsItemManager : ItemManager
    {
        private readonly LogKind _kind;
        internal LogsItemManager(LogKind kind) { _kind = kind; }

        public override void Init() { }
        public override void Close() { }

        public override ItemNodeUserControl GenerateOverviewUserControl() => new LogsOverviewUserControl(_kind);

        public override List<Item> GetItems() => new List<Item>();
        public override List<Item> GetItems(Item parentItem) => new List<Item>();
        public override Item GetItem(FQID fqid) => null;
        public override Item CreateItem(Item parentItem, FQID suggestedFQID) => null;
        public override void DeleteItem(Item item) { }

        public override UserControl GenerateDetailUserControl() => null;
        public override void FillUserControl(Item item) { }
        public override void ClearUserControl() { }
        public override void ReleaseUserControl() { }
        public override bool ValidateAndSaveUserControl() => true;
    }

    // GenerateOverviewUserControl is typed to ItemNodeUserControl, so the viewer is
    // hosted in one. Dock = Fill because the host does not impose a layout.
    internal sealed class LogsOverviewUserControl : ItemNodeUserControl
    {
        public LogsOverviewUserControl(LogKind kind)
        {
            Dock = DockStyle.Fill;
            Controls.Add(new LogTypePage(kind) { Dock = DockStyle.Fill });
        }
    }
}
