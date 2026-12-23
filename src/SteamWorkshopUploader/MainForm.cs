using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Steamworks;
using SteamWorkshopUploader.Services;

namespace SteamWorkshopUploader
{
    public sealed class MainForm : Form
    {
        private readonly uint? _cliAppId;
        private UploaderSettings _settings = new();
        private List<InstalledSteamGame> _installedGames = new();
        private uint _connectedAppId;
        private string _connectedGameName = string.Empty;

        // Section 0: Steam & Game selector
        private ComboBox _appIdCombo;
        private Button _connectButton;
        private Button _rescanGamesButton;
        private Label _steamStatusLabel;

        // Section 1: Mode & Workshop item
        private RadioButton _radioUpdate;
        private RadioButton _radioNew;
        private ComboBox _itemCombo;
        private Button _refreshListButton;
        private Button _fetchDetailsButton;
        private Button _openWebButton;
        private Label _selectedItemInfoLabel;
        private Button _fillMetadataButton;

        // Section 2: Content folder & preview
        private TextBox _folderTextBox;
        private Button _browseFolderButton;
        private Label _folderInfoLabel;
        private Label _warningLabel;
        private TextBox _previewTextBox;
        private Button _browsePreviewButton;
        private Button _clearPreviewButton;
        private Label _previewInfoLabel;
        private PictureBox _previewPictureBox;

        // Section 3: Metadata & tags
        private CheckBox _chkUpdateTitle;
        private CheckBox _chkUpdateDesc;
        private CheckBox _chkUpdatePreview;
        private CheckBox _chkUpdateVisibility;
        private CheckBox _chkUpdateTags;
        private TextBox _titleTextBox;
        private TextBox _descTextBox;
        private ComboBox _visibilityCombo;
        private Label _currentTagsLabel;
        private CheckedListBox _tagsCheckedList;
        private TextBox _customTagTextBox;
        private Button _addTagButton;
        private Button _fetchTagsButton;
        private TextBox _changeNoteTextBox;

        // Section 4 & 5: Actions & log
        private Button _uploadButton;
        private ProgressBar _progressBar;
        private Label _progressLabel;
        private TextBox _logTextBox;

        private readonly Timer _callbackTimer;
        private bool _steamInitialized;
        private bool _isUploading;
        private bool _suppressItemSelectionEvents;
        private ModFolderReport _lastFolderReport;
        private PreviewFileReport _lastPreviewReport;
        private WorkshopItemChoice _currentSelectedDetails;

        private UGCUpdateHandle_t _currentUpdateHandle = UGCUpdateHandle_t.Invalid;
        private PublishedFileId_t _pendingPublishedId = PublishedFileId_t.Invalid;
        private UGCQueryHandle_t _activeQueryHandle = UGCQueryHandle_t.Invalid;
        private UGCQueryHandle_t _detailQueryHandle = UGCQueryHandle_t.Invalid;
        private UGCQueryHandle_t _tagQueryHandle = UGCQueryHandle_t.Invalid;
        private uint _tagQueryPage;

        private readonly Dictionary<string, string> _knownTags = new(StringComparer.OrdinalIgnoreCase);

        private string _pendingTitle;
        private string _pendingDescription;
        private string _pendingContentFolder;
        private string _pendingPreviewFile;
        private string _pendingChangeNote;
        private ERemoteStoragePublishedFileVisibility _pendingVisibility;
        private List<string> _pendingTags = new();
        private bool _pendingSetTitle;
        private bool _pendingSetDesc;
        private bool _pendingSetPreview;
        private bool _pendingSetVisibility;
        private bool _pendingSetTags;

        private CallResult<SteamUGCQueryCompleted_t> _queryCallResult;
        private CallResult<SteamUGCQueryCompleted_t> _detailQueryCallResult;
        private CallResult<SteamUGCQueryCompleted_t> _tagQueryCallResult;
        private CallResult<CreateItemResult_t> _createItemCallResult;
        private CallResult<SubmitItemUpdateResult_t> _submitUpdateCallResult;

        private sealed class AppIdChoice
        {
            public uint AppId { get; init; }
            public string Name { get; init; } = string.Empty;
            public string TagLabel { get; init; } = string.Empty;

            public override string ToString()
            {
                if (!string.IsNullOrWhiteSpace(Name))
                    return string.IsNullOrWhiteSpace(TagLabel) ? $"{AppId} - {Name}" : $"{AppId} - {Name} [{TagLabel}]";
                return AppId.ToString();
            }
        }

        private sealed class WorkshopItemChoice
        {
            public ulong Id { get; init; }
            public string Title { get; init; } = string.Empty;
            public string Description { get; init; } = string.Empty;
            public ERemoteStoragePublishedFileVisibility Visibility { get; init; }
            public List<string> Tags { get; init; } = new();
            public uint TimeUpdated { get; init; }

            public override string ToString() =>
                string.IsNullOrWhiteSpace(Title) ? Id.ToString() : $"{Id} - {Title}";
        }

        private sealed class VisibilityChoice
        {
            public string Label { get; init; }
            public ERemoteStoragePublishedFileVisibility Value { get; init; }
            public override string ToString() => Label;
        }

        private sealed class TagChoice
        {
            public string Tag { get; init; }
            public string DisplayName { get; init; }

            public override string ToString() =>
                !string.IsNullOrWhiteSpace(DisplayName) && !string.Equals(DisplayName, Tag, StringComparison.OrdinalIgnoreCase)
                    ? $"{DisplayName} ({Tag})"
                    : Tag;
        }

        public MainForm(uint? cliAppId = null)
        {
            _cliAppId = cliAppId;

            Text = "Steam 创意工坊上传器 (Steam Workshop Uploader)";
            Font = new Font("Microsoft YaHei UI", 9.25f);
            Size = new Size(920, 960);
            MinimumSize = new Size(800, 820);
            StartPosition = FormStartPosition.CenterScreen;

            BuildUi();

            _callbackTimer = new Timer { Interval = 50 };
            _callbackTimer.Tick += OnCallbackTimerTick;

            Load += OnFormLoad;
            FormClosed += OnFormClosed;
        }

        private void BuildUi()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 6
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            root.Controls.Add(BuildSteamGameGroup(), 0, 0);
            root.Controls.Add(BuildModeGroup(), 0, 1);
            root.Controls.Add(BuildContentGroup(), 0, 2);
            root.Controls.Add(BuildMetadataGroup(), 0, 3);
            root.Controls.Add(BuildActionPanel(), 0, 4);
            root.Controls.Add(BuildLogGroup(), 0, 5);

            Controls.Add(root);
        }

        private Control BuildSteamGameGroup()
        {
            var group = new GroupBox
            {
                Text = "Steam 连接与目标游戏 (AppID)",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            layout.Controls.Add(new Label { Text = "目标游戏：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 0);
            _appIdCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _appIdCombo.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    OnConnectGameClick(this, EventArgs.Empty);
                }
            };

            _connectButton = new Button { Text = "连接 / 切换游戏", Width = 128, Height = 27, Margin = new Padding(6, 2, 4, 0) };
            _connectButton.Click += OnConnectGameClick;

            _rescanGamesButton = new Button { Text = "扫描本机游戏", Width = 110, Height = 27, Margin = new Padding(0, 2, 0, 0) };
            _rescanGamesButton.Click += OnRescanGamesClick;

            layout.Controls.Add(_appIdCombo, 1, 0);
            layout.Controls.Add(_connectButton, 2, 0);
            layout.Controls.Add(_rescanGamesButton, 3, 0);

            _steamStatusLabel = new Label
            {
                AutoSize = true,
                Text = "请选择或输入目标游戏的 Steam AppID，然后点击“连接 / 切换游戏”。",
                ForeColor = Color.DimGray,
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, 5, 0, 0)
            };
            layout.SetColumnSpan(_steamStatusLabel, 4);
            layout.Controls.Add(_steamStatusLabel, 0, 1);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildModeGroup()
        {
            var group = new GroupBox
            {
                Text = "1. 上传模式与工坊条目",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 5,
                RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var modeFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
            _radioUpdate = new RadioButton { Text = "更新已有模组", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 18, 2) };
            _radioNew = new RadioButton { Text = "上传新模组", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
            _radioUpdate.CheckedChanged += (_, _) => UpdateModeControls();
            _radioNew.CheckedChanged += (_, _) => UpdateModeControls();
            modeFlow.Controls.Add(_radioUpdate);
            modeFlow.Controls.Add(_radioNew);

            layout.SetColumnSpan(modeFlow, 5);
            layout.Controls.Add(modeFlow, 0, 0);

            layout.Controls.Add(new Label { Text = "已有工坊 ID：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 1);
            _itemCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _itemCombo.TextChanged += (_, _) =>
            {
                if (_suppressItemSelectionEvents)
                    return;

                bool hasId = TryGetSelectedItemId(out ulong id);
                _openWebButton.Enabled = _radioUpdate.Checked && !_isUploading && hasId;
                _fetchDetailsButton.Enabled = _radioUpdate.Checked && _steamInitialized && !_isUploading && hasId;
                if (!hasId || (_currentSelectedDetails != null && _currentSelectedDetails.Id != id))
                {
                    _currentSelectedDetails = null;
                    _selectedItemInfoLabel.Text = "可从下拉列表选择已发布模组，或输入任意工坊 ID 后点击“查询详情”。";
                    _fillMetadataButton.Enabled = false;
                }
            };
            _itemCombo.SelectedIndexChanged += (_, _) =>
            {
                if (_suppressItemSelectionEvents)
                    return;
                ApplySelectedItemState();
            };

            _refreshListButton = new Button { Text = "刷新列表", Width = 80, Height = 27, Margin = new Padding(6, 2, 4, 0) };
            _refreshListButton.Click += (_, _) => QueryMyPublishedItems();

            _fetchDetailsButton = new Button { Text = "查询详情", Width = 80, Height = 27, Margin = new Padding(0, 2, 4, 0) };
            _fetchDetailsButton.Click += (_, _) =>
            {
                if (TryGetSelectedItemId(out ulong id))
                    QuerySingleItemDetails(id);
            };

            _openWebButton = new Button { Text = "打开网页", Width = 80, Height = 27, Margin = new Padding(0, 2, 0, 0) };
            _openWebButton.Click += (_, _) => OpenSelectedItemWebPage();

            layout.Controls.Add(_itemCombo, 1, 1);
            layout.Controls.Add(_refreshListButton, 2, 1);
            layout.Controls.Add(_fetchDetailsButton, 3, 1);
            layout.Controls.Add(_openWebButton, 4, 1);

            var detailBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 5, 0, 0)
            };
            detailBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            detailBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _selectedItemInfoLabel = new Label
            {
                AutoSize = true,
                ForeColor = Color.DimGray,
                Anchor = AnchorStyles.Left,
                Text = "可从下拉列表选择已发布模组，或输入任意工坊 ID 后点击“查询详情”。"
            };
            _fillMetadataButton = new Button
            {
                Text = "填入标题/简介/可见性",
                Width = 152,
                Height = 25,
                Enabled = false,
                Margin = new Padding(8, 0, 0, 0)
            };
            _fillMetadataButton.Click += OnFillMetadataClick;

            detailBar.Controls.Add(_selectedItemInfoLabel, 0, 0);
            detailBar.Controls.Add(_fillMetadataButton, 1, 0);
            layout.SetColumnSpan(detailBar, 5);
            layout.Controls.Add(detailBar, 0, 2);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildContentGroup()
        {
            var group = new GroupBox
            {
                Text = "2. 模组文件夹与封面预览",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 4
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            layout.Controls.Add(new Label { Text = "模组文件夹：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 0);
            _folderTextBox = new TextBox { Dock = DockStyle.Fill };
            _folderTextBox.TextChanged += (_, _) => InspectModFolder();
            _browseFolderButton = new Button { Text = "浏览...", Width = 80, Height = 27, Margin = new Padding(6, 0, 0, 0) };
            _browseFolderButton.Click += OnBrowseFolderClick;
            layout.Controls.Add(_folderTextBox, 1, 0);
            layout.SetColumnSpan(_folderTextBox, 2);
            layout.Controls.Add(_browseFolderButton, 3, 0);

            _folderInfoLabel = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 4, 0, 2) };
            layout.SetColumnSpan(_folderInfoLabel, 4);
            layout.Controls.Add(_folderInfoLabel, 0, 1);

            _warningLabel = new Label { AutoSize = true, ForeColor = Color.DarkOrange, Margin = new Padding(0, 0, 0, 4), Visible = false };
            layout.SetColumnSpan(_warningLabel, 4);
            layout.Controls.Add(_warningLabel, 0, 2);

            var previewLeft = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 4,
                RowCount = 2,
                Margin = new Padding(0, 2, 0, 0)
            };
            previewLeft.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            previewLeft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            previewLeft.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            previewLeft.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            previewLeft.Controls.Add(new Label { Text = "封面图 (可选)：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 0);
            _previewTextBox = new TextBox { Dock = DockStyle.Fill };
            _previewTextBox.TextChanged += (_, _) => UpdatePreviewThumbnail();
            _browsePreviewButton = new Button { Text = "浏览...", Width = 80, Height = 27, Margin = new Padding(6, 0, 4, 0) };
            _browsePreviewButton.Click += OnBrowsePreviewClick;
            _clearPreviewButton = new Button { Text = "清空", Width = 60, Height = 27, Margin = new Padding(0, 0, 8, 0) };
            _clearPreviewButton.Click += (_, _) => _previewTextBox.Text = string.Empty;

            previewLeft.Controls.Add(_previewTextBox, 1, 0);
            previewLeft.Controls.Add(_browsePreviewButton, 2, 0);
            previewLeft.Controls.Add(_clearPreviewButton, 3, 0);

            _previewInfoLabel = new Label
            {
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 4, 0, 0),
                Text = "未选择封面图（Steam 建议不超过 1 MB）。"
            };
            previewLeft.SetColumnSpan(_previewInfoLabel, 4);
            previewLeft.Controls.Add(_previewInfoLabel, 0, 1);

            _previewPictureBox = new PictureBox
            {
                Size = new Size(128, 72),
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(28, 26, 34),
                Margin = new Padding(8, 2, 0, 0)
            };

            layout.SetColumnSpan(previewLeft, 3);
            layout.Controls.Add(previewLeft, 0, 3);
            layout.Controls.Add(_previewPictureBox, 3, 3);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildMetadataGroup()
        {
            var group = new GroupBox
            {
                Text = "3. 工坊信息、标签与更新选项",
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 6)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 6
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            var checkFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
            _chkUpdateTitle = new CheckBox { Text = "同时更新标题", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
            _chkUpdateDesc = new CheckBox { Text = "同时更新简介", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
            _chkUpdatePreview = new CheckBox { Text = "同时更新封面图", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
            _chkUpdateVisibility = new CheckBox { Text = "同时修改可见性", AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
            _chkUpdateTags = new CheckBox { Text = "同时更新标签", AutoSize = true };
            _chkUpdateTitle.CheckedChanged += (_, _) => UpdateModeControls();
            _chkUpdateDesc.CheckedChanged += (_, _) => UpdateModeControls();
            _chkUpdateVisibility.CheckedChanged += (_, _) => UpdateModeControls();
            _chkUpdateTags.CheckedChanged += (_, _) => UpdateModeControls();
            checkFlow.Controls.AddRange(new Control[] { _chkUpdateTitle, _chkUpdateDesc, _chkUpdatePreview, _chkUpdateVisibility, _chkUpdateTags });

            layout.SetColumnSpan(checkFlow, 2);
            layout.Controls.Add(checkFlow, 0, 0);

            layout.Controls.Add(new Label { Text = "工坊标题：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 6, 0) }, 0, 1);
            _titleTextBox = new TextBox { Dock = DockStyle.Fill };
            layout.Controls.Add(_titleTextBox, 1, 1);

            layout.Controls.Add(new Label { Text = "工坊简介：", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 2);
            _descTextBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, Height = 56, ScrollBars = ScrollBars.Vertical };
            layout.Controls.Add(_descTextBox, 1, 2);

            layout.Controls.Add(new Label { Text = "可见性：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 6, 0) }, 0, 3);
            _visibilityCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            _visibilityCombo.Items.AddRange(new object[]
            {
                new VisibilityChoice { Label = "仅自己可见 (Private)", Value = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate },
                new VisibilityChoice { Label = "仅好友可见 (Friends Only)", Value = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly },
                new VisibilityChoice { Label = "公开 (Public)", Value = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic },
                new VisibilityChoice { Label = "不公开列出 (Unlisted)", Value = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted }
            });
            _visibilityCombo.SelectedIndex = 0;
            layout.Controls.Add(_visibilityCombo, 1, 3);

            layout.Controls.Add(new Label { Text = "工坊标签：", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 4);
            layout.Controls.Add(BuildTagsPanel(), 1, 4);

            layout.Controls.Add(new Label { Text = "更新说明：", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 6, 0) }, 0, 5);
            _changeNoteTextBox = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "例如：v1.1.0 修复已知问题并优化兼容性" };
            layout.Controls.Add(_changeNoteTextBox, 1, 5);

            group.Controls.Add(layout);
            return group;
        }

        private Control BuildTagsPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                Margin = new Padding(0, 2, 0, 2)
            };
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _currentTagsLabel = new Label
            {
                Text = "当前模组标签：（等待连接 Steam 读取）",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 2, 0, 4)
            };

            _tagsCheckedList = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                Height = 76,
                MultiColumn = true,
                ColumnWidth = 175,
                CheckOnClick = true,
                IntegralHeight = false
            };

            var toolbar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 4, 0, 0)
            };
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _customTagTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                PlaceholderText = "手动添加标签（逗号分隔，例如 Gameplay, QoL）"
            };
            _addTagButton = new Button { Text = "添加", Width = 64, Height = 26, Margin = new Padding(6, 0, 4, 0) };
            _addTagButton.Click += OnAddCustomTagsClick;

            _fetchTagsButton = new Button { Text = "从 Steam 拉取标签", Width = 132, Height = 26, Margin = new Padding(0) };
            _fetchTagsButton.Click += (_, _) => QueryWorkshopTags(1);

            toolbar.Controls.Add(_customTagTextBox, 0, 0);
            toolbar.Controls.Add(_addTagButton, 1, 0);
            toolbar.Controls.Add(_fetchTagsButton, 2, 0);

            panel.Controls.Add(_currentTagsLabel, 0, 0);
            panel.Controls.Add(_tagsCheckedList, 0, 1);
            panel.Controls.Add(toolbar, 0, 2);
            return panel;
        }

        private Control BuildActionPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 6)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _uploadButton = new Button
            {
                Text = "开始更新模组",
                Width = 150,
                Height = 34,
                Font = new Font(Font, FontStyle.Bold)
            };
            _uploadButton.Click += OnUploadClick;

            _progressBar = new ProgressBar { Dock = DockStyle.Fill, Height = 26, Minimum = 0, Maximum = 100, Margin = new Padding(10, 4, 10, 4) };
            _progressLabel = new Label { Text = "就绪", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 0) };

            panel.Controls.Add(_uploadButton, 0, 0);
            panel.Controls.Add(_progressBar, 1, 0);
            panel.Controls.Add(_progressLabel, 2, 0);
            return panel;
        }

        private Control BuildLogGroup()
        {
            var group = new GroupBox
            {
                Text = "运行日志",
                Dock = DockStyle.Fill,
                Padding = new Padding(8)
            };

            _logTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White,
                Font = new Font("Consolas", 9f)
            };

            group.Controls.Add(_logTextBox);
            return group;
        }

        private void OnFormLoad(object sender, EventArgs e)
        {
            _settings = SettingsStore.Load();
            RescanSteamGames(logResult: true);

            uint initialAppId = _cliAppId ?? _settings.LastAppId;
            if (initialAppId > 0)
            {
                SelectOrDisplayAppId(initialAppId);
                ApplyProfileForAppId(initialAppId);
                ConnectToAppId(initialAppId, verbose: false);
            }
            else
            {
                _steamStatusLabel.Text = "请选择或输入目标游戏的 Steam AppID，然后点击“连接 / 切换游戏”。";
                _steamStatusLabel.ForeColor = Color.DimGray;
                AppendLog("首次启动：请在上方选择本机 Steam 游戏或手动输入 AppID 后点击“连接 / 切换游戏”。");
            }

            InspectModFolder();
            UpdatePreviewThumbnail();
            UpdateModeControls();
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            SaveCurrentProfileAndSettings();
            _callbackTimer.Stop();

            ReleaseQueryHandles();

            _queryCallResult?.Dispose();
            _detailQueryCallResult?.Dispose();
            _tagQueryCallResult?.Dispose();
            _createItemCallResult?.Dispose();
            _submitUpdateCallResult?.Dispose();

            if (_steamInitialized)
            {
                SteamAPI.Shutdown();
                _steamInitialized = false;
            }

            _previewPictureBox.Image?.Dispose();
        }

        private void ReleaseQueryHandles()
        {
            if (_activeQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_activeQueryHandle);
                _activeQueryHandle = UGCQueryHandle_t.Invalid;
            }

            if (_detailQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_detailQueryHandle);
                _detailQueryHandle = UGCQueryHandle_t.Invalid;
            }

            if (_tagQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_tagQueryHandle);
                _tagQueryHandle = UGCQueryHandle_t.Invalid;
            }
        }

        private void OnRescanGamesClick(object sender, EventArgs e)
        {
            string currentText = _appIdCombo.Text;
            RescanSteamGames(logResult: true);
            if (TryParseIdFromText(currentText, out ulong id) && id > 0 && id <= uint.MaxValue)
            {
                SelectOrDisplayAppId((uint)id);
            }
        }

        private void RescanSteamGames(bool logResult)
        {
            _installedGames = SteamLibraryScanner.ScanInstalledGames();
            var entries = new List<AppIdChoice>();
            var addedIds = new HashSet<uint>();

            foreach (RecentAppEntry recent in _settings.RecentApps ?? Enumerable.Empty<RecentAppEntry>())
            {
                if (recent.AppId == 0 || !addedIds.Add(recent.AppId))
                    continue;

                InstalledSteamGame matched = _installedGames.FirstOrDefault(g => g.AppId == recent.AppId);
                string name = matched != null && !string.IsNullOrWhiteSpace(matched.Name) ? matched.Name : recent.Name;
                entries.Add(new AppIdChoice
                {
                    AppId = recent.AppId,
                    Name = name,
                    TagLabel = "最近"
                });
            }

            foreach (InstalledSteamGame game in _installedGames)
            {
                if (game.AppId == 0 || !addedIds.Add(game.AppId))
                    continue;

                entries.Add(new AppIdChoice
                {
                    AppId = game.AppId,
                    Name = game.Name
                });
            }

            _appIdCombo.Items.Clear();
            foreach (AppIdChoice choice in entries)
            {
                _appIdCombo.Items.Add(choice);
            }

            if (logResult)
            {
                AppendLog($"已扫描本机 Steam 库，发现 {_installedGames.Count} 个游戏/应用。");
            }
        }

        private void OnConnectGameClick(object sender, EventArgs e)
        {
            if (_isUploading)
                return;

            if (!TryGetTargetAppId(out uint targetAppId, out string targetGameName))
            {
                MessageBox.Show(this, "请输入或选择有效的 Steam AppID（正整数）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_connectedAppId > 0)
            {
                SaveCurrentProfileAndSettings();
            }

            _settings.LastAppId = targetAppId;
            SettingsStore.UpsertRecentApp(_settings, targetAppId, targetGameName);
            SettingsStore.Save(_settings);

            if (!_steamInitialized)
            {
                ApplyProfileForAppId(targetAppId);
                ConnectToAppId(targetAppId, verbose: true);
                return;
            }

            if (_connectedAppId == targetAppId)
            {
                AppendLog($"当前已连接到目标游戏 AppID: {targetAppId}，正在刷新列表与标签...");
                QueryMyPublishedItems();
                QueryWorkshopTags(1);
                return;
            }

            AppendLog($"正在切换目标游戏到 AppID: {targetAppId}，Steamworks SDK 需重启进程以重新绑定 AppID...");
            ReleaseQueryHandles();
            _callbackTimer.Stop();
            SteamAPI.Shutdown();
            _steamInitialized = false;

            if (Program.RelaunchWithAppId(targetAppId))
            {
                Application.Exit();
            }
            else
            {
                MessageBox.Show(this, "无法自动重启程序，请手动重新打开工具。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void ConnectToAppId(uint appId, bool verbose)
        {
            if (appId == 0)
                return;

            _connectedAppId = appId;
            _connectedGameName = ResolveGameName(appId);

            try
            {
                Program.PrepareSteamAppId(appId);
                _steamInitialized = SteamAPI.Init();
            }
            catch (Exception ex)
            {
                _steamInitialized = false;
                AppendLog($"SteamAPI.Init 异常：{ex.Message}");
            }

            if (_steamInitialized)
            {
                string persona = SteamFriends.GetPersonaName();
                string gameLabel = !string.IsNullOrWhiteSpace(_connectedGameName)
                    ? $"{_connectedGameName} (AppID: {appId})"
                    : $"AppID: {appId}";

                _steamStatusLabel.Text = $"已连接 Steam：{persona} | 当前目标：{gameLabel}";
                _steamStatusLabel.ForeColor = Color.DarkGreen;
                _callbackTimer.Start();

                _settings.LastAppId = appId;
                SettingsStore.UpsertRecentApp(_settings, appId, _connectedGameName);
                SettingsStore.Save(_settings);

                _queryCallResult ??= CallResult<SteamUGCQueryCompleted_t>.Create(OnQueryUserUgcCompleted);
                _detailQueryCallResult ??= CallResult<SteamUGCQueryCompleted_t>.Create(OnDetailQueryCompleted);
                _tagQueryCallResult ??= CallResult<SteamUGCQueryCompleted_t>.Create(OnTagQueryCompleted);
                _createItemCallResult ??= CallResult<CreateItemResult_t>.Create(OnCreateItemCompleted);
                _submitUpdateCallResult ??= CallResult<SubmitItemUpdateResult_t>.Create(OnSubmitItemUpdateCompleted);

                AppendLog($"已连接到本地 Steam 客户端（账号：{persona}，目标：{gameLabel}）。");
                QueryMyPublishedItems();
                QueryWorkshopTags(1);
            }
            else
            {
                _steamStatusLabel.Text = $"未连接到 Steam（AppID: {appId}）。请确认桌面 Steam 客户端已启动且已登录，再点击“连接 / 切换游戏”。";
                _steamStatusLabel.ForeColor = Color.Firebrick;
                if (verbose)
                {
                    AppendLog("连接 Steam 失败：请确认桌面 Steam 客户端已启动、已登录，且 AppID 有效。");
                }
            }

            UpdateModeControls();
        }

        private string ResolveGameName(uint appId)
        {
            InstalledSteamGame installed = _installedGames.FirstOrDefault(g => g.AppId == appId);
            if (installed != null && !string.IsNullOrWhiteSpace(installed.Name))
                return installed.Name;

            RecentAppEntry recent = _settings.RecentApps?.FirstOrDefault(r => r.AppId == appId);
            if (recent != null && !string.IsNullOrWhiteSpace(recent.Name))
                return recent.Name;

            return string.Empty;
        }

        private void SelectOrDisplayAppId(uint appId)
        {
            for (int i = 0; i < _appIdCombo.Items.Count; i++)
            {
                if (_appIdCombo.Items[i] is AppIdChoice choice && choice.AppId == appId)
                {
                    _appIdCombo.SelectedIndex = i;
                    return;
                }
            }

            string name = ResolveGameName(appId);
            _appIdCombo.Text = string.IsNullOrWhiteSpace(name) ? appId.ToString() : $"{appId} - {name}";
        }

        private bool TryGetTargetAppId(out uint appId, out string gameName)
        {
            appId = 0;
            gameName = string.Empty;

            if (_appIdCombo.SelectedItem is AppIdChoice choice && choice.AppId > 0)
            {
                appId = choice.AppId;
                gameName = choice.Name;
                return true;
            }

            if (TryParseIdFromText(_appIdCombo.Text, out ulong parsed) && parsed > 0 && parsed <= uint.MaxValue)
            {
                appId = (uint)parsed;
                gameName = ResolveGameName(appId);
                return true;
            }

            return false;
        }

        private void ApplyProfileForAppId(uint appId)
        {
            if (appId == 0)
                return;

            AppProfile profile = SettingsStore.GetOrCreateProfile(_settings, appId);
            _folderTextBox.Text = profile.LastFolder ?? string.Empty;
            _previewTextBox.Text = profile.LastPreview ?? string.Empty;

            _suppressItemSelectionEvents = true;
            try
            {
                _itemCombo.Text = profile.LastWorkshopId ?? string.Empty;
            }
            finally
            {
                _suppressItemSelectionEvents = false;
            }
        }

        private void SaveCurrentProfileAndSettings()
        {
            uint targetAppId = _connectedAppId;
            if (targetAppId == 0 && TryGetTargetAppId(out uint selectedAppId, out _))
            {
                targetAppId = selectedAppId;
            }

            if (targetAppId > 0)
            {
                AppProfile profile = SettingsStore.GetOrCreateProfile(_settings, targetAppId);
                profile.LastFolder = _folderTextBox.Text.Trim();
                profile.LastPreview = _previewTextBox.Text.Trim();
                profile.LastWorkshopId = TryGetSelectedItemId(out ulong id) ? id.ToString() : _itemCombo.Text.Trim();
                _settings.LastAppId = targetAppId;
            }

            SettingsStore.Save(_settings);
        }

        private void OnCallbackTimerTick(object sender, EventArgs e)
        {
            if (!_steamInitialized)
                return;

            SteamAPI.RunCallbacks();

            if (_isUploading && _currentUpdateHandle != UGCUpdateHandle_t.Invalid)
            {
                EItemUpdateStatus status = SteamUGC.GetItemUpdateProgress(_currentUpdateHandle, out ulong processed, out ulong total);
                int pct = total > 0 ? (int)Math.Min(100, Math.Round(processed * 100.0 / total)) : 0;
                _progressBar.Value = pct;
                _progressLabel.Text = $"{DescribeUpdateStatus(status)} ({pct}%)";
            }
        }

        private static string DescribeUpdateStatus(EItemUpdateStatus status) => status switch
        {
            EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig => "正在准备配置",
            EItemUpdateStatus.k_EItemUpdateStatusPreparingContent => "正在打包模组内容",
            EItemUpdateStatus.k_EItemUpdateStatusUploadingContent => "正在上传模组文件",
            EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile => "正在上传封面图",
            EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges => "正在提交工坊变更",
            _ => "等待响应"
        };

        private static string DescribeVisibility(ERemoteStoragePublishedFileVisibility visibility) => visibility switch
        {
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic => "公开",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly => "仅好友可见",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate => "仅自己可见",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted => "不公开列出",
            _ => visibility.ToString()
        };

        private void UpdateModeControls()
        {
            bool isUpdate = _radioUpdate.Checked;
            bool hasItemId = TryGetSelectedItemId(out _);

            _appIdCombo.Enabled = !_isUploading;
            _connectButton.Enabled = !_isUploading;
            _rescanGamesButton.Enabled = !_isUploading;

            _itemCombo.Enabled = isUpdate && !_isUploading;
            _refreshListButton.Enabled = isUpdate && _steamInitialized && !_isUploading;
            _fetchDetailsButton.Enabled = isUpdate && _steamInitialized && !_isUploading && hasItemId;
            _openWebButton.Enabled = isUpdate && !_isUploading && hasItemId;
            _fillMetadataButton.Enabled = isUpdate && !_isUploading && _currentSelectedDetails != null;

            _chkUpdateTitle.Visible = isUpdate;
            _chkUpdateDesc.Visible = isUpdate;
            _chkUpdatePreview.Visible = isUpdate;
            _chkUpdateVisibility.Visible = isUpdate;
            _chkUpdateTags.Visible = isUpdate;

            _chkUpdateTitle.Enabled = !_isUploading;
            _chkUpdateDesc.Enabled = !_isUploading;
            _chkUpdatePreview.Enabled = !_isUploading;
            _chkUpdateVisibility.Enabled = !_isUploading;
            _chkUpdateTags.Enabled = !_isUploading;

            _titleTextBox.Enabled = !_isUploading && (!isUpdate || _chkUpdateTitle.Checked);
            _descTextBox.Enabled = !_isUploading && (!isUpdate || _chkUpdateDesc.Checked);
            _visibilityCombo.Enabled = !_isUploading && (!isUpdate || _chkUpdateVisibility.Checked);

            bool tagsEditable = !_isUploading && (!isUpdate || _chkUpdateTags.Checked);
            _tagsCheckedList.Enabled = tagsEditable;
            _customTagTextBox.Enabled = tagsEditable;
            _addTagButton.Enabled = tagsEditable;
            _fetchTagsButton.Enabled = _steamInitialized && !_isUploading;

            _folderTextBox.Enabled = !_isUploading;
            _browseFolderButton.Enabled = !_isUploading;
            _previewTextBox.Enabled = !_isUploading;
            _browsePreviewButton.Enabled = !_isUploading;
            _clearPreviewButton.Enabled = !_isUploading;
            _changeNoteTextBox.Enabled = !_isUploading;
            _radioUpdate.Enabled = !_isUploading;
            _radioNew.Enabled = !_isUploading;

            _uploadButton.Text = isUpdate ? "开始更新模组" : "开始上传新模组";
            _uploadButton.Enabled = _steamInitialized && _connectedAppId > 0 && !_isUploading;
        }

        private void OnBrowseFolderClick(object sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "选择要上传到创意工坊的模组文件夹",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_folderTextBox.Text) ? _folderTextBox.Text : AppContext.BaseDirectory
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _folderTextBox.Text = dialog.SelectedPath;
            }
        }

        private void OnBrowsePreviewClick(object sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "选择封面图 (PNG / JPG，Steam 建议不超过 1 MB)",
                Filter = "图片文件 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|所有文件 (*.*)|*.*"
            };
            if (Directory.Exists(_folderTextBox.Text))
            {
                dialog.InitialDirectory = _folderTextBox.Text;
            }

            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _previewTextBox.Text = dialog.FileName;
            }
        }

        private void InspectModFolder()
        {
            string folder = _folderTextBox.Text.Trim();
            _warningLabel.Visible = false;
            _warningLabel.Text = string.Empty;

            ModFolderReport report = ModFolderInspector.InspectFolder(folder);
            _lastFolderReport = report;

            if (!report.Exists)
            {
                _folderInfoLabel.Text = string.IsNullOrEmpty(folder) ? "请选择模组文件夹。" : "指定的模组文件夹不存在。";
                _folderInfoLabel.ForeColor = Color.Firebrick;
                return;
            }

            if (report.FileCount == 0)
            {
                _folderInfoLabel.Text = "警告：所选模组文件夹为空（0 个文件）。";
                _folderInfoLabel.ForeColor = Color.Firebrick;
                return;
            }

            string sizeText = ModFolderInspector.FormatBytes(report.TotalBytes);
            if (report.Metadata != null)
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(report.Metadata.Name)) parts.Add($"名称={report.Metadata.Name}");
                if (!string.IsNullOrEmpty(report.Metadata.Version)) parts.Add($"版本={report.Metadata.Version}");
                if (!string.IsNullOrEmpty(report.Metadata.Author)) parts.Add($"作者={report.Metadata.Author}");
                if (!string.IsNullOrEmpty(report.Metadata.Id)) parts.Add($"ID={report.Metadata.Id}");

                string metaSummary = parts.Count > 0 ? string.Join(" | ", parts) : "已读取元数据";
                _folderInfoLabel.Text = $"文件数={report.FileCount} | 总体积={sizeText} | {report.Metadata.SourceFile}: {metaSummary}";

                if (string.IsNullOrWhiteSpace(_titleTextBox.Text) && !string.IsNullOrEmpty(report.Metadata.Name))
                    _titleTextBox.Text = report.Metadata.Name;
                if (string.IsNullOrWhiteSpace(_descTextBox.Text) && !string.IsNullOrEmpty(report.Metadata.Description))
                    _descTextBox.Text = report.Metadata.Description;
            }
            else
            {
                _folderInfoLabel.Text = $"文件数={report.FileCount} | 总体积={sizeText}（未检测到 xml/json 元数据，可直接上传通用模组）";
            }

            _folderInfoLabel.ForeColor = Color.DarkGreen;

            if (string.IsNullOrWhiteSpace(_previewTextBox.Text) && !string.IsNullOrEmpty(report.AutoPreviewPath))
            {
                _previewTextBox.Text = report.AutoPreviewPath;
            }

            if (report.SuspiciousFiles.Count > 0)
            {
                string preview = string.Join(", ", report.SuspiciousFiles.Take(5));
                string extra = report.SuspiciousFiles.Count > 5 ? $" 等 {report.SuspiciousFiles.Count} 项" : string.Empty;
                _warningLabel.Text = $"注意：检测到疑似开发/临时文件将一并上传：{preview}{extra}";
                _warningLabel.Visible = true;
            }
        }

        private void UpdatePreviewThumbnail()
        {
            _previewPictureBox.Image?.Dispose();
            _previewPictureBox.Image = null;

            string path = _previewTextBox.Text.Trim();
            if (string.IsNullOrEmpty(path))
            {
                _lastPreviewReport = null;
                _previewInfoLabel.Text = "未选择封面图（Steam 建议不超过 1 MB）。";
                _previewInfoLabel.ForeColor = Color.DimGray;
                return;
            }

            PreviewFileReport report = ModFolderInspector.InspectPreview(path);
            _lastPreviewReport = report;

            if (!report.Exists)
            {
                _previewInfoLabel.Text = "找不到指定的封面图文件。";
                _previewInfoLabel.ForeColor = Color.Firebrick;
                return;
            }

            string sizeText = ModFolderInspector.FormatBytes(report.FileBytes);
            if (!report.IsValidImage)
            {
                _previewInfoLabel.Text = $"无法解析为有效图片（大小：{sizeText}）。";
                _previewInfoLabel.ForeColor = Color.Firebrick;
                return;
            }

            if (report.ExceedsSteamLimit)
            {
                _previewInfoLabel.Text = $"尺寸：{report.Width}×{report.Height} | 大小：{sizeText} — 超出 Steam 封面图限制 1 MB，建议压缩后上传！";
                _previewInfoLabel.ForeColor = Color.Firebrick;
            }
            else
            {
                _previewInfoLabel.Text = $"尺寸：{report.Width}×{report.Height} | 大小：{sizeText}（符合 Steam 1 MB 限制）";
                _previewInfoLabel.ForeColor = Color.DarkGreen;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                _previewPictureBox.Image = new Bitmap(img);
            }
            catch
            {
                // Ignore thumbnail rendering errors
            }
        }

        private void QueryMyPublishedItems()
        {
            if (!_steamInitialized || _connectedAppId == 0)
                return;

            if (_activeQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_activeQueryHandle);
                _activeQueryHandle = UGCQueryHandle_t.Invalid;
            }

            AccountID_t accountId = SteamUser.GetSteamID().GetAccountID();
            var appId = new AppId_t(_connectedAppId);
            _activeQueryHandle = SteamUGC.CreateQueryUserUGCRequest(
                accountId,
                EUserUGCList.k_EUserUGCList_Published,
                EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
                EUserUGCListSortOrder.k_EUserUGCListSortOrder_LastUpdatedDesc,
                appId,
                appId,
                1
            );
            SteamUGC.SetReturnLongDescription(_activeQueryHandle, true);

            SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(_activeQueryHandle);
            _queryCallResult.Set(call);
            AppendLog($"正在获取 AppID {_connectedAppId} 名下已发布的工坊模组列表...");
        }

        private void OnQueryUserUgcCompleted(SteamUGCQueryCompleted_t param, bool bIOFailure)
        {
            try
            {
                if (bIOFailure || param.m_eResult != EResult.k_EResultOK)
                {
                    AppendLog($"获取工坊列表失败：{param.m_eResult} (IOFailure={bIOFailure})");
                    return;
                }

                string previousText = _itemCombo.Text;
                _suppressItemSelectionEvents = true;
                try
                {
                    _itemCombo.Items.Clear();

                    for (uint i = 0; i < param.m_unNumResultsReturned; i++)
                    {
                        if (SteamUGC.GetQueryUGCResult(param.m_handle, i, out SteamUGCDetails_t details))
                        {
                            List<(string tag, string displayName)> tagPairs = ReadTagsFromQuery(param.m_handle, i, details);
                            MergeKnownTags(tagPairs);
                            _itemCombo.Items.Add(BuildWorkshopItemChoice(details, tagPairs));
                        }
                    }

                    RebuildTagsChecklist(preserveChecked: true);
                    AppendLog($"已获取 {param.m_unNumResultsReturned} 个已发布模组。");

                    if (TryParseIdFromText(previousText, out ulong targetId))
                    {
                        SelectOrRestoreItemId(targetId);
                    }
                    else if (_itemCombo.Items.Count > 0)
                    {
                        _itemCombo.SelectedIndex = 0;
                    }
                }
                finally
                {
                    _suppressItemSelectionEvents = false;
                }

                ApplySelectedItemState();
            }
            finally
            {
                if (_activeQueryHandle != UGCQueryHandle_t.Invalid)
                {
                    SteamUGC.ReleaseQueryUGCRequest(_activeQueryHandle);
                    _activeQueryHandle = UGCQueryHandle_t.Invalid;
                }
                UpdateModeControls();
            }
        }

        private void QuerySingleItemDetails(ulong publishedFileId)
        {
            if (!_steamInitialized || publishedFileId == 0)
                return;

            if (_detailQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_detailQueryHandle);
                _detailQueryHandle = UGCQueryHandle_t.Invalid;
            }

            _detailQueryHandle = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(publishedFileId) }, 1);
            SteamUGC.SetReturnLongDescription(_detailQueryHandle, true);

            SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(_detailQueryHandle);
            _detailQueryCallResult.Set(call);
            AppendLog($"正在查询工坊条目 {publishedFileId} 的详细信息...");
        }

        private void OnDetailQueryCompleted(SteamUGCQueryCompleted_t param, bool bIOFailure)
        {
            try
            {
                if (bIOFailure || param.m_eResult != EResult.k_EResultOK || param.m_unNumResultsReturned == 0)
                {
                    AppendLog($"查询工坊条目详情失败：{param.m_eResult} (IOFailure={bIOFailure}, Count={param.m_unNumResultsReturned})");
                    return;
                }

                if (!SteamUGC.GetQueryUGCResult(param.m_handle, 0, out SteamUGCDetails_t details) || details.m_eResult != EResult.k_EResultOK)
                {
                    AppendLog($"读取工坊条目详情失败：{details.m_eResult}");
                    return;
                }

                List<(string tag, string displayName)> tagPairs = ReadTagsFromQuery(param.m_handle, 0, details);
                MergeKnownTags(tagPairs);
                WorkshopItemChoice loaded = BuildWorkshopItemChoice(details, tagPairs);

                _suppressItemSelectionEvents = true;
                try
                {
                    int existingIdx = -1;
                    for (int i = 0; i < _itemCombo.Items.Count; i++)
                    {
                        if (_itemCombo.Items[i] is WorkshopItemChoice item && item.Id == loaded.Id)
                        {
                            existingIdx = i;
                            break;
                        }
                    }

                    if (existingIdx >= 0)
                    {
                        _itemCombo.Items[existingIdx] = loaded;
                        _itemCombo.SelectedIndex = existingIdx;
                    }
                    else
                    {
                        _itemCombo.Items.Insert(0, loaded);
                        _itemCombo.SelectedIndex = 0;
                    }
                }
                finally
                {
                    _suppressItemSelectionEvents = false;
                }

                _currentSelectedDetails = loaded;
                UpdateSelectedItemInfoLabel(loaded);
                _currentTagsLabel.Text = loaded.Tags.Count > 0
                    ? $"当前模组标签：{string.Join(", ", loaded.Tags)}"
                    : "当前模组标签：（无）";
                RebuildTagsChecklist(preserveChecked: false, forceCheckedTags: loaded.Tags);
                AppendLog($"已加载条目 {loaded.Id}：{loaded.Title}（可见性：{DescribeVisibility(loaded.Visibility)}，标签：{loaded.Tags.Count} 个）。");
            }
            finally
            {
                if (_detailQueryHandle != UGCQueryHandle_t.Invalid)
                {
                    SteamUGC.ReleaseQueryUGCRequest(_detailQueryHandle);
                    _detailQueryHandle = UGCQueryHandle_t.Invalid;
                }
                UpdateModeControls();
            }
        }

        private static WorkshopItemChoice BuildWorkshopItemChoice(SteamUGCDetails_t details, List<(string tag, string displayName)> tagPairs) => new()
        {
            Id = details.m_nPublishedFileId.m_PublishedFileId,
            Title = details.m_rgchTitle ?? string.Empty,
            Description = details.m_rgchDescription ?? string.Empty,
            Visibility = details.m_eVisibility,
            Tags = tagPairs.Select(p => p.tag).ToList(),
            TimeUpdated = details.m_rtimeUpdated
        };

        private void ApplySelectedItemState()
        {
            if (_itemCombo.SelectedItem is WorkshopItemChoice item)
            {
                _currentSelectedDetails = item;
                UpdateSelectedItemInfoLabel(item);

                _currentTagsLabel.Text = item.Tags.Count > 0
                    ? $"当前模组标签：{string.Join(", ", item.Tags)}"
                    : "当前模组标签：（无）";

                MergeKnownTags(item.Tags.Select(t => (t, t)));
                RebuildTagsChecklist(preserveChecked: false, forceCheckedTags: item.Tags);
            }
            else
            {
                _currentSelectedDetails = null;
                _selectedItemInfoLabel.Text = "可从下拉列表选择已发布模组，或输入任意工坊 ID 后点击“查询详情”。";
                _currentTagsLabel.Text = "当前模组标签：（未从列表选中或暂无标签）";
            }

            UpdateModeControls();
        }

        private void UpdateSelectedItemInfoLabel(WorkshopItemChoice item)
        {
            string updatedText = item.TimeUpdated > 0
                ? DateTimeOffset.FromUnixTimeSeconds(item.TimeUpdated).ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : "未知";
            _selectedItemInfoLabel.Text = $"已读取：{item.Title} | 可见性：{DescribeVisibility(item.Visibility)} | 更新：{updatedText}";
        }

        private void OnFillMetadataClick(object sender, EventArgs e)
        {
            if (_currentSelectedDetails == null)
                return;

            _titleTextBox.Text = _currentSelectedDetails.Title ?? string.Empty;
            _descTextBox.Text = _currentSelectedDetails.Description ?? string.Empty;
            SelectVisibility(_currentSelectedDetails.Visibility);

            AppendLog($"已回填条目 {_currentSelectedDetails.Id} 的标题、简介与可见性（{DescribeVisibility(_currentSelectedDetails.Visibility)}）。");
        }

        private void SelectVisibility(ERemoteStoragePublishedFileVisibility visibility)
        {
            for (int i = 0; i < _visibilityCombo.Items.Count; i++)
            {
                if (_visibilityCombo.Items[i] is VisibilityChoice choice && choice.Value == visibility)
                {
                    _visibilityCombo.SelectedIndex = i;
                    return;
                }
            }
        }

        private void QueryWorkshopTags(uint page)
        {
            if (!_steamInitialized || _connectedAppId == 0)
                return;

            if (_tagQueryHandle != UGCQueryHandle_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(_tagQueryHandle);
                _tagQueryHandle = UGCQueryHandle_t.Invalid;
            }

            _tagQueryPage = page;
            var appId = new AppId_t(_connectedAppId);
            _tagQueryHandle = SteamUGC.CreateQueryAllUGCRequest(
                EUGCQuery.k_EUGCQuery_RankedByVote,
                EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items,
                appId,
                appId,
                page
            );

            SteamAPICall_t call = SteamUGC.SendQueryUGCRequest(_tagQueryHandle);
            _tagQueryCallResult.Set(call);
            if (page == 1)
            {
                AppendLog($"正在从 Steam 创意工坊拉取 AppID {_connectedAppId} 的现有标签...");
            }
        }

        private void OnTagQueryCompleted(SteamUGCQueryCompleted_t param, bool bIOFailure)
        {
            bool loadNextPage = false;
            try
            {
                if (bIOFailure || param.m_eResult != EResult.k_EResultOK)
                {
                    AppendLog($"拉取工坊标签失败：{param.m_eResult} (IOFailure={bIOFailure})");
                    return;
                }

                for (uint i = 0; i < param.m_unNumResultsReturned; i++)
                {
                    if (SteamUGC.GetQueryUGCResult(param.m_handle, i, out SteamUGCDetails_t details))
                    {
                        List<(string tag, string displayName)> tagPairs = ReadTagsFromQuery(param.m_handle, i, details);
                        MergeKnownTags(tagPairs);
                    }
                }

                RebuildTagsChecklist(preserveChecked: true);

                if (_tagQueryPage == 1 && param.m_unNumResultsReturned >= 50)
                {
                    loadNextPage = true;
                }
                else
                {
                    AppendLog(_knownTags.Count > 0
                        ? $"已从 Steam 创意工坊获取到 {_knownTags.Count} 个标签。"
                        : "已扫描创意工坊前排模组，暂未发现已有标签，可在下方手动添加标签。");
                }
            }
            finally
            {
                if (_tagQueryHandle != UGCQueryHandle_t.Invalid)
                {
                    SteamUGC.ReleaseQueryUGCRequest(_tagQueryHandle);
                    _tagQueryHandle = UGCQueryHandle_t.Invalid;
                }
            }

            if (loadNextPage)
            {
                QueryWorkshopTags(2);
            }
        }

        private static List<(string tag, string displayName)> ReadTagsFromQuery(UGCQueryHandle_t handle, uint itemIndex, SteamUGCDetails_t details)
        {
            var result = new List<(string tag, string displayName)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            uint tagCount = SteamUGC.GetQueryUGCNumTags(handle, itemIndex);
            for (uint t = 0; t < tagCount; t++)
            {
                if (SteamUGC.GetQueryUGCTag(handle, itemIndex, t, out string tagName, 256)
                    && !string.IsNullOrWhiteSpace(tagName))
                {
                    string cleanTag = tagName.Trim();
                    string display = SteamUGC.GetQueryUGCTagDisplayName(handle, itemIndex, t, out string disp, 256) && !string.IsNullOrWhiteSpace(disp)
                        ? disp.Trim()
                        : cleanTag;

                    if (seen.Add(cleanTag))
                    {
                        result.Add((cleanTag, display));
                    }
                }
            }

            if (result.Count == 0 && !string.IsNullOrWhiteSpace(details.m_rgchTags))
            {
                foreach (string raw in details.m_rgchTags.Split(','))
                {
                    string clean = raw.Trim();
                    if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    {
                        result.Add((clean, clean));
                    }
                }
            }

            return result;
        }

        private void MergeKnownTags(IEnumerable<(string tag, string displayName)> pairs)
        {
            foreach ((string tag, string displayName) in pairs)
            {
                if (string.IsNullOrWhiteSpace(tag))
                    continue;

                if (!_knownTags.TryGetValue(tag, out string existing)
                    || string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
                {
                    _knownTags[tag] = string.IsNullOrWhiteSpace(displayName) ? tag : displayName;
                }
            }
        }

        private void RebuildTagsChecklist(bool preserveChecked, IEnumerable<string> forceCheckedTags = null)
        {
            var checkedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (preserveChecked)
            {
                foreach (object item in _tagsCheckedList.CheckedItems)
                {
                    if (item is TagChoice tc)
                        checkedSet.Add(tc.Tag);
                }
            }

            if (forceCheckedTags != null)
            {
                foreach (string tag in forceCheckedTags)
                {
                    if (!string.IsNullOrWhiteSpace(tag))
                        checkedSet.Add(tag.Trim());
                }
            }

            _tagsCheckedList.BeginUpdate();
            try
            {
                _tagsCheckedList.Items.Clear();
                foreach (KeyValuePair<string, string> kv in _knownTags.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var choice = new TagChoice { Tag = kv.Key, DisplayName = kv.Value };
                    int index = _tagsCheckedList.Items.Add(choice);
                    if (checkedSet.Contains(kv.Key))
                    {
                        _tagsCheckedList.SetItemChecked(index, true);
                    }
                }
            }
            finally
            {
                _tagsCheckedList.EndUpdate();
            }
        }

        private void OnAddCustomTagsClick(object sender, EventArgs e)
        {
            string raw = _customTagTextBox.Text.Trim();
            if (string.IsNullOrEmpty(raw))
                return;

            var added = raw
                .Split(new[] { ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => !string.IsNullOrEmpty(t))
                .ToList();

            if (added.Count == 0)
                return;

            MergeKnownTags(added.Select(t => (t, t)));
            RebuildTagsChecklist(preserveChecked: true, forceCheckedTags: added);
            _customTagTextBox.Clear();
            AppendLog($"已添加并勾选标签：{string.Join(", ", added)}");
        }

        private List<string> GetCheckedTags()
        {
            var tags = new List<string>();
            foreach (object item in _tagsCheckedList.CheckedItems)
            {
                if (item is TagChoice tc)
                    tags.Add(tc.Tag);
            }
            return tags;
        }

        private void SelectOrRestoreItemId(ulong id)
        {
            for (int i = 0; i < _itemCombo.Items.Count; i++)
            {
                if (_itemCombo.Items[i] is WorkshopItemChoice item && item.Id == id)
                {
                    _itemCombo.SelectedIndex = i;
                    return;
                }
            }

            _itemCombo.Text = id.ToString();
        }

        private void OnUploadClick(object sender, EventArgs e)
        {
            if (!_steamInitialized || _connectedAppId == 0 || _isUploading)
                return;

            string folder = _folderTextBox.Text.Trim();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "请先选择有效的模组文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ModFolderReport report = _lastFolderReport ?? ModFolderInspector.InspectFolder(folder);
            if (!report.Exists || report.FileCount == 0)
            {
                MessageBox.Show(this, "所选模组文件夹为空，请至少包含一个要上传的文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool isUpdate = _radioUpdate.Checked;
            PublishedFileId_t targetId = PublishedFileId_t.Invalid;

            if (isUpdate)
            {
                if (!TryGetSelectedItemId(out ulong parsedId) || parsedId == 0)
                {
                    MessageBox.Show(this, "请输入或选择有效的已有工坊 ID。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                targetId = new PublishedFileId_t(parsedId);
            }
            else if (string.IsNullOrWhiteSpace(_titleTextBox.Text))
            {
                MessageBox.Show(this, "上传新模组时请填写工坊标题。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string previewFile = _previewTextBox.Text.Trim();
            bool shouldSetPreview = (!isUpdate || _chkUpdatePreview.Checked) && !string.IsNullOrEmpty(previewFile);
            if (shouldSetPreview)
            {
                if (!File.Exists(previewFile))
                {
                    MessageBox.Show(this, $"找不到指定的封面图：{previewFile}", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                PreviewFileReport previewReport = _lastPreviewReport ?? ModFolderInspector.InspectPreview(previewFile);
                if (previewReport.ExceedsSteamLimit)
                {
                    DialogResult res = MessageBox.Show(
                        this,
                        $"所选封面图大小为 {ModFolderInspector.FormatBytes(previewReport.FileBytes)}，超过 Steam 创意工坊推荐上限 1 MB，可能导致上传失败。\n\n仍要继续上传吗？",
                        "封面图超过 1 MB",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning
                    );
                    if (res != DialogResult.Yes)
                        return;
                }
            }

            _pendingContentFolder = folder;
            _pendingPreviewFile = previewFile;
            _pendingTitle = _titleTextBox.Text.Trim();
            _pendingDescription = _descTextBox.Text;
            _pendingChangeNote = _changeNoteTextBox.Text.Trim();
            _pendingVisibility = (_visibilityCombo.SelectedItem as VisibilityChoice)?.Value
                ?? ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
            _pendingTags = GetCheckedTags();

            _pendingSetTitle = !isUpdate || _chkUpdateTitle.Checked;
            _pendingSetDesc = !isUpdate || _chkUpdateDesc.Checked;
            _pendingSetPreview = shouldSetPreview;
            _pendingSetVisibility = !isUpdate || _chkUpdateVisibility.Checked;
            _pendingSetTags = !isUpdate || _chkUpdateTags.Checked;

            _isUploading = true;
            _progressBar.Value = 0;
            _progressLabel.Text = "正在初始化上传...";
            UpdateModeControls();
            SaveCurrentProfileAndSettings();

            if (isUpdate)
            {
                _pendingPublishedId = targetId;
                AppendLog($"开始更新工坊条目 {targetId.m_PublishedFileId} (AppID: {_connectedAppId})，源目录：{folder}");
                BeginItemUpdate(targetId);
            }
            else
            {
                AppendLog($"正在向 Steam 申请创建新的创意工坊条目 (AppID: {_connectedAppId})...");
                SteamAPICall_t createCall = SteamUGC.CreateItem(
                    new AppId_t(_connectedAppId),
                    EWorkshopFileType.k_EWorkshopFileTypeCommunity
                );
                _createItemCallResult.Set(createCall);
            }
        }

        private void OnCreateItemCompleted(CreateItemResult_t param, bool bIOFailure)
        {
            if (bIOFailure || param.m_eResult != EResult.k_EResultOK)
            {
                FinishUploadWithError($"创建新工坊条目失败：{param.m_eResult} (IOFailure={bIOFailure})");
                return;
            }

            _pendingPublishedId = param.m_nPublishedFileId;
            AppendLog($"新工坊条目已创建，ID = {_pendingPublishedId.m_PublishedFileId}");

            if (param.m_bUserNeedsToAcceptWorkshopLegalAgreement)
            {
                AppendLog("提示：你的账号尚未同意《Steam 创意工坊法律协议》，上传后请打开条目网页点击同意。");
            }

            BeginItemUpdate(_pendingPublishedId);
        }

        private void BeginItemUpdate(PublishedFileId_t publishedId)
        {
            var appId = new AppId_t(_connectedAppId);
            _currentUpdateHandle = SteamUGC.StartItemUpdate(appId, publishedId);
            if (_currentUpdateHandle == UGCUpdateHandle_t.Invalid)
            {
                FinishUploadWithError("StartItemUpdate 返回了无效句柄。");
                return;
            }

            if (!SteamUGC.SetItemContent(_currentUpdateHandle, _pendingContentFolder))
            {
                FinishUploadWithError("SetItemContent 失败，请检查文件夹路径。");
                return;
            }

            if (_pendingSetTitle && !string.IsNullOrEmpty(_pendingTitle))
                SteamUGC.SetItemTitle(_currentUpdateHandle, _pendingTitle);

            if (_pendingSetDesc)
                SteamUGC.SetItemDescription(_currentUpdateHandle, _pendingDescription ?? string.Empty);

            if (_pendingSetPreview)
                SteamUGC.SetItemPreview(_currentUpdateHandle, _pendingPreviewFile);

            if (_pendingSetVisibility)
                SteamUGC.SetItemVisibility(_currentUpdateHandle, _pendingVisibility);

            if (_pendingSetTags)
            {
                SteamUGC.SetItemTags(_currentUpdateHandle, _pendingTags, false);
                AppendLog(_pendingTags.Count > 0
                    ? $"已设置提交标签：{string.Join(", ", _pendingTags)}"
                    : "已清空提交标签。");
            }

            SteamAPICall_t submitCall = SteamUGC.SubmitItemUpdate(_currentUpdateHandle, _pendingChangeNote);
            _submitUpdateCallResult.Set(submitCall);
            AppendLog("已提交上传任务，正在推送内容到 Steam...");
        }

        private void OnSubmitItemUpdateCompleted(SubmitItemUpdateResult_t param, bool bIOFailure)
        {
            _currentUpdateHandle = UGCUpdateHandle_t.Invalid;
            _isUploading = false;

            if (bIOFailure || param.m_eResult != EResult.k_EResultOK)
            {
                _progressLabel.Text = $"失败：{param.m_eResult}";
                AppendLog($"上传失败：{param.m_eResult} (IOFailure={bIOFailure})");
                UpdateModeControls();
                MessageBox.Show(this, $"上传失败：{param.m_eResult}", "上传失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ulong id = param.m_nPublishedFileId.m_PublishedFileId != 0
                ? param.m_nPublishedFileId.m_PublishedFileId
                : _pendingPublishedId.m_PublishedFileId;

            _progressBar.Value = 100;
            _progressLabel.Text = "上传成功！";
            string url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
            AppendLog($"上传成功！工坊 ID：{id}");
            AppendLog($"工坊页面：{url}");

            if (param.m_bUserNeedsToAcceptWorkshopLegalAgreement)
            {
                AppendLog("提示：需要你在网页上同意《Steam 创意工坊法律协议》后该条目才会对外可见。");
            }

            _radioUpdate.Checked = true;
            _suppressItemSelectionEvents = true;
            try
            {
                SelectOrRestoreItemId(id);
            }
            finally
            {
                _suppressItemSelectionEvents = false;
            }

            SaveCurrentProfileAndSettings();
            QueryMyPublishedItems();
            UpdateModeControls();

            string msg = $"上传成功！\n工坊 ID：{id}\n{url}" +
                (param.m_bUserNeedsToAcceptWorkshopLegalAgreement ? "\n\n（注意：请点击“打开网页”同意创意工坊协议。）" : "");
            MessageBox.Show(this, msg, "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void FinishUploadWithError(string message)
        {
            _currentUpdateHandle = UGCUpdateHandle_t.Invalid;
            _isUploading = false;
            _progressLabel.Text = "上传失败";
            AppendLog(message);
            UpdateModeControls();
            MessageBox.Show(this, message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private bool TryGetSelectedItemId(out ulong id)
        {
            if (_itemCombo.SelectedItem is WorkshopItemChoice choice)
            {
                id = choice.Id;
                return id > 0;
            }

            return TryParseIdFromText(_itemCombo.Text, out id) && id > 0;
        }

        private static bool TryParseIdFromText(string text, out ulong id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string token = text.Trim().Split(new[] { ' ', '-', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return ulong.TryParse(token, out id);
        }

        private void OpenSelectedItemWebPage()
        {
            if (!TryGetSelectedItemId(out ulong id))
                return;

            string url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private void AppendLog(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            if (_logTextBox.TextLength > 0)
                _logTextBox.AppendText(Environment.NewLine);
            _logTextBox.AppendText(line);
        }
    }
}
