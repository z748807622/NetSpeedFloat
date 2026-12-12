using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace NetSpeedFloat
{
    /// <summary>
    /// Modal editor for the widget's rows: which adapters each row covers, its alias, whether
    /// it draws a graph, and the display order. Everything is edited on a working copy and only
    /// committed when the user presses OK.
    /// </summary>
    internal sealed class RowSettingsForm : Form
    {
        private readonly List<SpeedRow> _rows;
        private readonly List<AdapterInfo> _adapters = new List<AdapterInfo>();
        private readonly List<string> _itemIds = new List<string>();

        private readonly ListView _list;
        private readonly TextBox _labelBox;
        private readonly CheckBox _autoAll;
        private readonly CheckedListBox _adapterList;
        private readonly CheckBox _graphBox;
        private readonly CheckBox _headerBox;
        private readonly Button _deleteButton;

        private bool _loading;
        private int _index;

        public RowSettingsForm(IList<SpeedRow> rows, bool showOverallGraph, bool topMost)
        {
            _rows = SpeedRows.Clone(rows);
            SpeedRows.Normalize(_rows);
            BuildAdapterList();

            Text = Strings.RowsTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 400);
            TopMost = topMost;
            AutoScaleMode = AutoScaleMode.Font;

            Label listHint = new Label();
            listHint.Text = Strings.RowsListHint;
            listHint.Location = new Point(14, 10);
            listHint.AutoSize = true;
            Controls.Add(listHint);

            _list = new ListView();
            _list.Location = new Point(14, 32);
            _list.Size = new Size(320, 236);
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.Columns.Add(Strings.ColumnAlias, 96, HorizontalAlignment.Left);
            _list.Columns.Add(Strings.ColumnAdapters, 150, HorizontalAlignment.Left);
            _list.Columns.Add(Strings.ColumnGraph, 56, HorizontalAlignment.Left);
            _list.SelectedIndexChanged += OnSelectionChanged;
            Controls.Add(_list);

            Button addButton = MakeButton(Strings.AddRow, 14, 278, 84);
            addButton.Click += OnAddClick;
            Controls.Add(addButton);

            _deleteButton = MakeButton(Strings.DeleteRow, 104, 278, 84);
            _deleteButton.Click += OnDeleteClick;
            Controls.Add(_deleteButton);

            Button upButton = MakeButton(Strings.MoveUp, 196, 278, 70);
            upButton.Click += OnMoveUpClick;
            Controls.Add(upButton);

            Button downButton = MakeButton(Strings.MoveDown, 272, 278, 70);
            downButton.Click += OnMoveDownClick;
            Controls.Add(downButton);

            Label aliasCaption = new Label();
            aliasCaption.Text = Strings.AliasCaption;
            aliasCaption.Location = new Point(348, 10);
            aliasCaption.AutoSize = true;
            Controls.Add(aliasCaption);

            _labelBox = new TextBox();
            _labelBox.Location = new Point(348, 30);
            _labelBox.Size = new Size(238, 24);
            _labelBox.MaxLength = SpeedRows.MaxLabelLength;
            _labelBox.TextChanged += OnLabelChanged;
            Controls.Add(_labelBox);

            _autoAll = new CheckBox();
            _autoAll.Text = Strings.AutoAllAdapters;
            _autoAll.Location = new Point(348, 60);
            _autoAll.Size = new Size(238, 22);
            _autoAll.CheckedChanged += OnAutoAllChanged;
            Controls.Add(_autoAll);

            _adapterList = new CheckedListBox();
            _adapterList.Location = new Point(348, 86);
            _adapterList.Size = new Size(238, 146);
            _adapterList.CheckOnClick = true;
            _adapterList.IntegralHeight = false;
            _adapterList.ItemCheck += OnAdapterItemCheck;
            Controls.Add(_adapterList);

            _graphBox = new CheckBox();
            _graphBox.Text = Strings.ShowRowGraph;
            _graphBox.Location = new Point(348, 238);
            _graphBox.Size = new Size(238, 22);
            _graphBox.CheckedChanged += OnGraphChanged;
            Controls.Add(_graphBox);

            Label hint = new Label();
            hint.Text = Strings.Format(Strings.RowsHint, SpeedRows.MaxRows);
            hint.Location = new Point(348, 264);
            hint.Size = new Size(238, 44);
            Controls.Add(hint);

            _headerBox = new CheckBox();
            _headerBox.Text = Strings.ShowOverallGraph;
            _headerBox.Location = new Point(14, 316);
            _headerBox.Size = new Size(430, 22);
            _headerBox.Checked = showOverallGraph;
            Controls.Add(_headerBox);

            Button cancel = MakeButton(Strings.Cancel, 400, 352, 84);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            Button ok = MakeButton(Strings.OK, 492, 352, 84);
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);

            AcceptButton = ok;
            CancelButton = cancel;

            RefreshList();
            if (_rows.Count > 0)
            {
                SelectRow(0);
            }
        }

        /// <summary>Working copy of the rows, with the ids preserved.</summary>
        public List<SpeedRow> Rows
        {
            get { return _rows; }
        }

        public bool ShowOverallGraph
        {
            get { return _headerBox.Checked; }
        }

        private SpeedRow Current
        {
            get { return _index >= 0 && _index < _rows.Count ? _rows[_index] : null; }
        }

        private void BuildAdapterList()
        {
            _adapters.Clear();
            _adapters.AddRange(SpeedSampler.GetAdapters());

            for (int i = 0; i < _rows.Count; i++)
            {
                List<string> ids = _rows[i].AdapterIds;
                for (int k = 0; k < ids.Count; k++)
                {
                    if (FindAdapter(ids[k]) != null)
                    {
                        continue;
                    }
                    AdapterInfo missing = new AdapterInfo();
                    missing.Id = ids[k];
                    missing.Name = Strings.Format(Strings.RemovedAdapter, ShortId(ids[k]));
                    missing.Description = ids[k];
                    missing.IsUp = true;
                    missing.Type = NetworkInterfaceType.Ethernet;
                    _adapters.Add(missing);
                }
            }
        }

        private AdapterInfo FindAdapter(string id)
        {
            for (int i = 0; i < _adapters.Count; i++)
            {
                if (string.Equals(_adapters[i].Id, id, StringComparison.Ordinal))
                {
                    return _adapters[i];
                }
            }
            return null;
        }

        private static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return string.Empty;
            }
            string text = id.Trim();
            if (text.Length > 2 && text[0] == '{' && text[text.Length - 1] == '}')
            {
                text = text.Substring(1, text.Length - 2);
            }
            return text.Length > 8 ? text.Substring(0, 8) : text;
        }

        private static Button MakeButton(string text, int x, int y, int width)
        {
            Button button = new Button();
            button.Text = text;
            button.Location = new Point(x, y);
            button.Size = new Size(width, 28);
            return button;
        }

        private void OnSelectionChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }
            if (_list.SelectedIndices.Count == 0)
            {
                return;
            }
            LoadRow(_list.SelectedIndices[0]);
        }

        private void LoadRow(int index)
        {
            _loading = true;
            try
            {
                _index = index;
                if (index >= 0 && index < _rows.Count)
                {
                    SpeedRow row = _rows[index];
                    _labelBox.Text = row.Label == null ? string.Empty : row.Label;
                    _autoAll.Checked = row.AllAdapters;
                    _graphBox.Checked = row.ShowGraph;
                    RebuildAdapterItems(row);
                    _adapterList.Enabled = !row.AllAdapters;
                }
                _deleteButton.Enabled = _rows.Count > 1;
            }
            finally
            {
                _loading = false;
            }
        }

        private void RebuildAdapterItems(SpeedRow row)
        {
            _adapterList.BeginUpdate();
            try
            {
                _adapterList.Items.Clear();
                _itemIds.Clear();
                for (int i = 0; i < _adapters.Count; i++)
                {
                    AdapterInfo adapter = _adapters[i];
                    _itemIds.Add(adapter.Id);
                    bool check = row.AllAdapters || ContainsId(row.AdapterIds, adapter.Id);
                    _adapterList.Items.Add(adapter.DisplayName, check);
                }
            }
            finally
            {
                _adapterList.EndUpdate();
            }
        }

        private static bool ContainsId(List<string> ids, string id)
        {
            if (ids == null)
            {
                return false;
            }
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void OnLabelChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }
            SpeedRow row = Current;
            if (row == null)
            {
                return;
            }
            row.Label = _labelBox.Text;
            RefreshRowItem(_index);
        }

        private void OnAutoAllChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }
            SpeedRow row = Current;
            if (row == null)
            {
                return;
            }

            row.AllAdapters = _autoAll.Checked;
            _adapterList.Enabled = !row.AllAdapters;

            _loading = true;
            try
            {
                row.AdapterIds.Clear();
                if (!row.AllAdapters)
                {
                    for (int i = 0; i < _itemIds.Count; i++)
                    {
                        row.AdapterIds.Add(_itemIds[i]);
                    }
                }
                for (int i = 0; i < _adapterList.Items.Count; i++)
                {
                    _adapterList.SetItemChecked(i, true);
                }
            }
            finally
            {
                _loading = false;
            }

            RefreshRowItem(_index);
        }

        private void OnAdapterItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_loading || e.Index < 0 || e.Index >= _itemIds.Count)
            {
                return;
            }
            SpeedRow row = Current;
            if (row == null)
            {
                return;
            }

            string id = _itemIds[e.Index];
            row.AllAdapters = false;
            row.AdapterIds.Remove(id);
            if (e.NewValue == CheckState.Checked)
            {
                row.AdapterIds.Add(id);
            }
            RefreshRowItem(_index);
        }

        private void OnGraphChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }
            SpeedRow row = Current;
            if (row == null)
            {
                return;
            }
            row.ShowGraph = _graphBox.Checked;
            RefreshRowItem(_index);
        }

        private void OnAddClick(object sender, EventArgs e)
        {
            if (_rows.Count >= SpeedRows.MaxRows)
            {
                MessageBox.Show(
                    this,
                    Strings.Format(Strings.TooManyRows, SpeedRows.MaxRows),
                    Strings.RowsTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            SpeedRow row = new SpeedRow();
            row.Id = NextRowId();
            row.AllAdapters = true;

            int insert = _index + 1;
            if (insert <= 0 || insert > _rows.Count)
            {
                insert = _rows.Count;
            }
            _rows.Insert(insert, row);
            RefreshList();
            SelectRow(insert);
        }

        private int NextRowId()
        {
            int next = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Id > next)
                {
                    next = _rows[i].Id;
                }
            }
            return next + 1;
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            if (_rows.Count <= 1 || _index < 0 || _index >= _rows.Count)
            {
                return;
            }
            _rows.RemoveAt(_index);
            RefreshList();
            SelectRow(Math.Min(_index, _rows.Count - 1));
        }

        private void OnMoveUpClick(object sender, EventArgs e)
        {
            if (_index <= 0 || _index >= _rows.Count)
            {
                return;
            }
            SpeedRow row = _rows[_index];
            _rows.RemoveAt(_index);
            _rows.Insert(_index - 1, row);
            RefreshList();
            SelectRow(_index - 1);
        }

        private void OnMoveDownClick(object sender, EventArgs e)
        {
            if (_index < 0 || _index >= _rows.Count - 1)
            {
                return;
            }
            SpeedRow row = _rows[_index];
            _rows.RemoveAt(_index);
            _rows.Insert(_index + 1, row);
            RefreshList();
            SelectRow(_index + 1);
        }

        private void RefreshList()
        {
            _loading = true;
            try
            {
                _list.BeginUpdate();
                try
                {
                    _list.Items.Clear();
                    for (int i = 0; i < _rows.Count; i++)
                    {
                        _list.Items.Add(BuildItem(_rows[i]));
                    }
                }
                finally
                {
                    _list.EndUpdate();
                }
                _deleteButton.Enabled = _rows.Count > 1;
            }
            finally
            {
                _loading = false;
            }
        }

        private ListViewItem BuildItem(SpeedRow row)
        {
            ListViewItem item = new ListViewItem(CaptionOf(row));
            item.SubItems.Add(SpeedRows.Describe(row, _adapters));
            item.SubItems.Add(row.ShowGraph ? Strings.Yes : Strings.No);
            return item;
        }

        private string CaptionOf(SpeedRow row)
        {
            if (!string.IsNullOrEmpty(row.Label))
            {
                return row.Label;
            }
            return Strings.Format(Strings.AutoPrefix, SpeedRows.ResolveLabel(row, _adapters));
        }

        private void RefreshRowItem(int index)
        {
            if (index < 0 || index >= _list.Items.Count || index >= _rows.Count)
            {
                return;
            }
            SpeedRow row = _rows[index];
            ListViewItem item = _list.Items[index];
            item.Text = CaptionOf(row);
            item.SubItems[1].Text = SpeedRows.Describe(row, _adapters);
            item.SubItems[2].Text = row.ShowGraph ? Strings.Yes : Strings.No;
        }

        private void SelectRow(int index)
        {
            if (index < 0 || index >= _list.Items.Count)
            {
                return;
            }
            _list.Items[index].Selected = true;
            _list.Items[index].Focused = true;
            _list.Items[index].EnsureVisible();
        }
    }
}