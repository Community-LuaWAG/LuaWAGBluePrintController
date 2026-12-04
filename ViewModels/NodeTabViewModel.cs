using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Data;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>结点列表的一行；只读 scan.json 的 nodes[]。</summary>
public sealed class NodeRowView
{
    public NodeRowView(string id, string kind, string cluster, bool entry, bool terminal)
    {
        Id = id;
        Kind = kind;
        Cluster = cluster;
        Entry = entry;
        Terminal = terminal;
        Flags = (entry ? "入口" : string.Empty)
                + (entry && terminal ? " / " : string.Empty)
                + (terminal ? "终点" : string.Empty);
        if (Flags.Length == 0)
        {
            Flags = "—";
        }
    }

    public string Id { get; }
    public string Kind { get; }
    public string Cluster { get; }
    public bool Entry { get; }
    public bool Terminal { get; }
    public string Flags { get; }
}

/// <summary>
/// 结点页：读检查器产物 scan.json，显示结点列表；当前结点从 state.json 读。
///
/// 【边界】不画图、不扫项目、不读 edges/issues、不跑检查器。
///   只做：搜索、选中、手动 ID、写 command.txt 的 jump 命令。
/// </summary>
public sealed class NodeTabViewModel : ObservableObject
{
    private readonly ObservableCollection<NodeRowView> _nodes = new();
    private string _inspectorPath = string.Empty;
    private string _scanPath = string.Empty;
    private string _debugDirectory = string.Empty;
    private string _searchText = string.Empty;
    private string _manualId = string.Empty;
    private string _currentNodeText = "当前：—";
    private string _summaryText = "还没有 scan.json。";
    private string _statusText = "未选择检查器 exe。";
    private NodeRowView? _selectedNode;

    public NodeTabViewModel()
    {
        Filtered = CollectionViewSource.GetDefaultView(_nodes);
        Filtered.Filter = FilterNode;
        ReloadCommand = new RelayCommand(LoadScan);
        JumpCommand = new RelayCommand(Jump, CanJump);
    }

    public ICollectionView Filtered { get; }
    public ObservableCollection<NodeRowView> Nodes => _nodes;
    public RelayCommand ReloadCommand { get; }
    public RelayCommand JumpCommand { get; }

    public string InspectorPath
    {
        get => _inspectorPath;
        private set => Set(ref _inspectorPath, value);
    }

    public string ScanPath
    {
        get => _scanPath;
        private set => Set(ref _scanPath, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                Filtered.Refresh();
            }
        }
    }

    public string ManualId
    {
        get => _manualId;
        set
        {
            if (Set(ref _manualId, value))
            {
                JumpCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public NodeRowView? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (Set(ref _selectedNode, value))
            {
                JumpCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string CurrentNodeText
    {
        get => _currentNodeText;
        private set => Set(ref _currentNodeText, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => Set(ref _summaryText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public bool HasInspector => InspectorPath.Length > 0;
    public bool HasNodes => _nodes.Count > 0;

    /// <summary>绑定检查器 exe；scan.json 固定在它的同级目录。</summary>
    public void SetInspector(string inspectorPath)
    {
        InspectorPath = inspectorPath ?? string.Empty;
        ScanPath = InspectorPath.Length > 0
            ? Path.Combine(Path.GetDirectoryName(InspectorPath) ?? string.Empty, "scan.json")
            : string.Empty;
        OnPropertyChanged(nameof(HasInspector));
        LoadScan();
    }

    /// <summary>引擎 debug/ 目录；决定“当前结点”和 jump 是否可用。</summary>
    public void SetDebugDirectory(string debugDirectory)
    {
        _debugDirectory = debugDirectory ?? string.Empty;
        RefreshCurrentNode();
        JumpCommand.RaiseCanExecuteChanged();
    }

    public void RefreshCurrentNode()
    {
        string path = Path.Combine(_debugDirectory, "state.json");
        try
        {
            if (_debugDirectory.Length == 0 || !File.Exists(path))
            {
                CurrentNodeText = "当前：—";
                return;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("node", out JsonElement node) &&
                node.ValueKind == JsonValueKind.String)
            {
                CurrentNodeText = "当前：" + (node.GetString() ?? "—");
            }
            else
            {
                CurrentNodeText = "当前：—（state.json 没有 node）";
            }
        }
        catch (Exception)
        {
            // 引擎正在重写 state.json ⇒ 保留上一次显示。
        }
    }

    public void LoadScan()
    {
        if (ScanPath.Length == 0)
        {
            StatusText = "未选择检查器 exe。";
            return;
        }
        if (!File.Exists(ScanPath))
        {
            StatusText = "还没有 scan.json（先在检查器里点重新扫描）。";
            SummaryText = "还没有 scan.json。";
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ScanPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("nodes", out JsonElement nodes) ||
                nodes.ValueKind != JsonValueKind.Array)
            {
                StatusText = "scan.json 格式不认识；保留旧清单。";
                return;
            }

            var parsed = new List<NodeRowView>();
            foreach (JsonElement item in nodes.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("id", out JsonElement id) ||
                    id.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string kind = item.TryGetProperty("kind", out JsonElement k) &&
                              k.ValueKind == JsonValueKind.String
                    ? k.GetString() ?? "—"
                    : "—";
                string cluster = item.TryGetProperty("cluster", out JsonElement c) &&
                                 c.ValueKind == JsonValueKind.String
                    ? c.GetString() ?? "—"
                    : "—";
                bool entry = item.TryGetProperty("entry", out JsonElement en) &&
                             en.ValueKind == JsonValueKind.True;
                bool terminal = item.TryGetProperty("terminal", out JsonElement te) &&
                                te.ValueKind == JsonValueKind.True;

                parsed.Add(new NodeRowView(id.GetString() ?? string.Empty,
                                           kind, cluster, entry, terminal));
            }

            _nodes.Clear();
            foreach (NodeRowView row in parsed)
            {
                _nodes.Add(row);
            }
            OnPropertyChanged(nameof(HasNodes));

            SummaryText = BuildSummary(root, parsed.Count);
            StatusText = $"已加载 {parsed.Count} 个结点 · "
                         + File.GetLastWriteTime(ScanPath).ToString("yyyy-MM-dd HH:mm:ss");
            Filtered.Refresh();
        }
        catch (Exception ex)
        {
            StatusText = "scan.json 读取/解析失败；保留旧清单：" + ex.Message;
        }
    }

    private string BuildSummary(JsonElement root, int loaded)
    {
        int nodes = loaded, edges = 0, dynamic = 0;
        if (root.TryGetProperty("summary", out JsonElement s) &&
            s.ValueKind == JsonValueKind.Object)
        {
            if (s.TryGetProperty("nodes", out JsonElement n) && n.TryGetInt32(out int nv))
            {
                nodes = nv;
            }
            if (s.TryGetProperty("edges", out JsonElement e) && e.TryGetInt32(out int ev))
            {
                edges = ev;
            }
            if (s.TryGetProperty("dynamic", out JsonElement d) && d.TryGetInt32(out int dv))
            {
                dynamic = dv;
            }
        }
        return $"清单：结点 {nodes} ／ 边 {edges} ／ 动态 {dynamic}";
    }

    private void Jump()
    {
        string target = ManualId.Trim();
        if (target.Length == 0)
        {
            target = SelectedNode?.Id ?? string.Empty;
        }
        if (target.Length == 0 || _debugDirectory.Length == 0)
        {
            return;
        }

        try
        {
            // V3 §12.5：command.txt 在控制台目录，引擎只读；不得写引擎 debug/。
            string commandPath = Path.Combine(AppContext.BaseDirectory, "command.txt");
            File.AppendAllText(commandPath, "jump " + target + "\n");
            StatusText = $"已写入 jump {target}（等待引擎读取）";
        }
        catch (Exception ex)
        {
            StatusText = "写 command.txt 失败：" + ex.Message;
        }
    }

    private bool CanJump()
        => _debugDirectory.Length > 0 &&
           (ManualId.Trim().Length > 0 || SelectedNode != null);

    private bool FilterNode(object item)
    {
        if (_searchText.Length == 0 || item is not NodeRowView node)
        {
            return true;
        }
        string q = _searchText.Trim();
        return node.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
               || node.Kind.Contains(q, StringComparison.OrdinalIgnoreCase)
               || node.Cluster.Contains(q, StringComparison.OrdinalIgnoreCase);
    }
}
