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
public sealed class NodeRowView : ObservableObject
{
    private bool _isCurrent;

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

    public bool IsCurrent
    {
        get => _isCurrent;
        set => Set(ref _isCurrent, value);
    }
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
    private string _currentNode = string.Empty;
    private string _controlDirectory = AppContext.BaseDirectory;
    private string _inspectorWarningText = string.Empty;
    private string _engineStateText = "引擎未连接";
    private string _alertText = string.Empty;
    private LivenessKind _engineLiveness = LivenessKind.Unknown;
    private string? _pendingJumpTarget;
    private DateTime _pendingJumpAtUtc;
    private DateTime _stateWriteUtc;
    private bool _currentInList;
    private string _visibleCountText = "0 / 0";

    private const double JumpVerifySeconds = 1.0;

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
                UpdateVisibleCount();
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
    public string InspectorWarningText => _inspectorWarningText;
    public bool HasInspectorWarning => _inspectorWarningText.Length > 0;
    public string EngineStateText => _engineStateText;
    public string AlertText => _alertText;
    public bool HasAlert => _alertText.Length > 0;
    public string VisibleCountText { get => _visibleCountText; private set => Set(ref _visibleCountText, value); }

    /// <summary>绑定检查器 exe；scan.json 固定在它的同级目录。</summary>
    public void SetInspector(string inspectorPath)
    {
        InspectorPath = inspectorPath ?? string.Empty;
        ScanPath = InspectorPath.Length > 0
            ? Path.Combine(Path.GetDirectoryName(InspectorPath) ?? string.Empty, "scan.json")
            : string.Empty;

        string fileName = Path.GetFileName(InspectorPath);
        _inspectorWarningText =
            InspectorPath.Length > 0 &&
            !string.Equals(fileName, "LuminosaGraphNodeInspector.exe",
                           StringComparison.OrdinalIgnoreCase)
                ? "检查器文件名不是 LuminosaGraphNodeInspector.exe；仍按同目录 scan.json 读取。"
                : string.Empty;
        OnPropertyChanged(nameof(HasInspector));
        OnPropertyChanged(nameof(InspectorWarningText));
        OnPropertyChanged(nameof(HasInspectorWarning));
        LoadScan();
    }

    /// <summary>测试/特殊启动用；生产默认控制台 exe 目录。</summary>
    public void SetControlDirectory(string controlDirectory)
    {
        _controlDirectory = string.IsNullOrEmpty(controlDirectory)
            ? AppContext.BaseDirectory
            : controlDirectory;
    }

    /// <summary>绑定引擎 liveness；Exited/Unknown 禁用跳转。</summary>
    public void SetEngineState(LivenessKind liveness)
    {
        _engineLiveness = liveness;
        _engineStateText = liveness switch
        {
            LivenessKind.Running => "引擎运行中",
            LivenessKind.Stuck => "引擎无响应（可能暂停）",
            LivenessKind.Exited => "引擎已退出/失联",
            _ => "引擎未连接",
        };
        _alertText = liveness switch
        {
            LivenessKind.Exited => "引擎已退出/失联；不能发起跳转。",
            LivenessKind.Unknown => "引擎未连接；不能发起跳转。",
            LivenessKind.Stuck => "引擎无响应（可能暂停）；仍可尝试跳转。",
            _ => string.Empty,
        };
        OnPropertyChanged(nameof(EngineStateText));
        OnPropertyChanged(nameof(AlertText));
        OnPropertyChanged(nameof(HasAlert));
        JumpCommand.RaiseCanExecuteChanged();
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
        if (_engineLiveness is LivenessKind.Unknown or LivenessKind.Exited)
        {
            _currentNode = string.Empty;
            _stateWriteUtc = default;
            _currentInList = false;
            CurrentNodeText = _engineLiveness == LivenessKind.Exited
                ? "当前：—（引擎已退出/失联）"
                : "当前：—";
            ApplyCurrentHighlight();
            return;
        }

        string? current = null;
        bool read = false;
        string path = Path.Combine(_debugDirectory, "state.json");
        try
        {
            if (_debugDirectory.Length == 0 || !File.Exists(path))
            {
                _stateWriteUtc = default;
                read = true;
            }
            else
            {
                _stateWriteUtc = File.GetLastWriteTimeUtc(path);
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("node", out JsonElement node) &&
                    node.ValueKind == JsonValueKind.String)
                {
                    current = node.GetString() ?? string.Empty;
                }
                read = true;
            }
        }
        catch (Exception)
        {
            // 引擎正在重写 state.json ⇒ 保留上一次显示。
        }

        if (read)
        {
            _currentNode = current ?? string.Empty;
            ApplyCurrentHighlight();
            UpdateCurrentNodeText();
        }
        CheckPendingJump(_currentNode);
    }

    private void ApplyCurrentHighlight()
    {
        _currentInList = false;
        foreach (NodeRowView row in _nodes)
        {
            bool isCurrent = _currentNode.Length > 0 &&
                             string.Equals(row.Id, _currentNode, StringComparison.Ordinal);
            row.IsCurrent = isCurrent;
            _currentInList |= isCurrent;
        }
    }

    private void UpdateCurrentNodeText()
    {
        if (_currentNode.Length == 0)
        {
            CurrentNodeText = _stateWriteUtc == default
                ? "当前：—"
                : "当前：—（state.json 没有 node）";
            return;
        }

        string age = string.Empty;
        if (_stateWriteUtc != default)
        {
            double seconds = Math.Max(0, (DateTime.UtcNow - _stateWriteUtc).TotalSeconds);
            age = $"（{seconds:F1} 秒前）";
        }

        string missing = _currentInList ? string.Empty : "（不在 scan.json 清单里）";
        CurrentNodeText = "当前：" + _currentNode + age + missing;
    }

    private void CheckPendingJump(string currentNode)
    {
        if (_pendingJumpTarget is null)
        {
            return;
        }

        if (currentNode.Length > 0 &&
            string.Equals(currentNode, _pendingJumpTarget, StringComparison.Ordinal))
        {
            string target = _pendingJumpTarget;
            _pendingJumpTarget = null;
            StatusText = $"已到达 {target}";
            return;
        }

        if ((DateTime.UtcNow - _pendingJumpAtUtc).TotalSeconds >= JumpVerifySeconds)
        {
            string target = _pendingJumpTarget;
            _pendingJumpTarget = null;
            StatusText = $"未到达 {target}；检查引擎是否运行、命令目录和结点 id。";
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
            StatusText = _nodes.Count > 0
                ? "还没有 scan.json；当前显示的是上一次清单。"
                : "还没有 scan.json（先在检查器里点重新扫描）。";
            SummaryText = _nodes.Count > 0
                ? "清单未更新；显示旧清单。"
                : "还没有 scan.json。";
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ScanPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("format", out JsonElement format) ||
                format.ValueKind != JsonValueKind.Number ||
                !format.TryGetInt32(out int formatValue) ||
                formatValue != 1)
            {
                StatusText = "scan.json 的 format 不认识（本控制台只认 1）；保留旧清单。";
                return;
            }
            if (!root.TryGetProperty("nodes", out JsonElement nodes) ||
                nodes.ValueKind != JsonValueKind.Array)
            {
                StatusText = "scan.json 缺少 nodes 数组；保留旧清单。";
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

            string? selectedId = SelectedNode?.Id;
            _nodes.Clear();
            foreach (NodeRowView row in parsed)
            {
                _nodes.Add(row);
            }
            SelectedNode = selectedId is null
                ? null
                : _nodes.FirstOrDefault(n => string.Equals(n.Id, selectedId,
                                                          StringComparison.Ordinal));
            OnPropertyChanged(nameof(HasNodes));

            ApplyCurrentHighlight();
            UpdateCurrentNodeText();
            SummaryText = BuildSummary(root, parsed.Count);
            StatusText = $"已加载 {parsed.Count} 个结点 · "
                         + File.GetLastWriteTime(ScanPath).ToString("yyyy-MM-dd HH:mm:ss");
            if (_inspectorWarningText.Length > 0)
            {
                StatusText += " · " + _inspectorWarningText;
            }
            Filtered.Refresh();
            UpdateVisibleCount();
        }
        catch (Exception ex)
        {
            StatusText = "scan.json 读取/解析失败；保留旧清单：" + ex.Message;
        }
    }

    private void UpdateVisibleCount()
    {
        int visible = Filtered.Cast<object>().Count();
        VisibleCountText = $"{visible} / {_nodes.Count}";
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
            // V3 §12.5：command.txt 在控制台目录，引擎只读；状态在引擎 debug。
            string commandPath = Path.Combine(_controlDirectory, "command.txt");
            File.AppendAllText(commandPath, "jump " + target + "\n");
            _pendingJumpTarget = target;
            _pendingJumpAtUtc = DateTime.UtcNow;
            StatusText = $"已写入 jump {target}（等待引擎读取，最多等 1 秒）";
        }
        catch (Exception ex)
        {
            StatusText = "写 command.txt 失败：" + ex.Message;
        }
    }

    private bool CanJump()
        => _debugDirectory.Length > 0 &&
           _engineLiveness is LivenessKind.Running or LivenessKind.Stuck &&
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
