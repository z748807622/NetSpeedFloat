using System;
using System.Drawing;
using System.Windows.Forms;

namespace NetSpeedFloat
{
    /// <summary>
    /// Small modal dialog that adjusts panel opacity, text opacity and overall size.
    /// Values are previewed live on the widget while the dialog is open.
    /// </summary>
    internal sealed class AppearanceForm : Form
    {
        private readonly Action<int, int, int> _preview;
        private readonly TrackBar _backgroundSlider;
        private readonly TrackBar _textSlider;
        private readonly TrackBar _sizeSlider;
        private readonly Label _backgroundValue;
        private readonly Label _textValue;
        private readonly Label _sizeValue;
        private bool _loading;

        public int BackgroundOpacity { get; private set; }
        public int TextOpacity { get; private set; }
        public int SizePercent { get; private set; }

        public AppearanceForm(
            int backgroundOpacity,
            int textOpacity,
            int sizePercent,
            bool topMost,
            Action<int, int, int> preview)
        {
            _preview = preview;
            BackgroundOpacity = Settings.Clamp(backgroundOpacity, 0, 100);
            TextOpacity = Settings.Clamp(textOpacity, 0, 100);
            SizePercent = Settings.Clamp(sizePercent, 60, 250);

            Text = Strings.AppearanceTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(382, 328);
            TopMost = topMost;
            AutoScaleMode = AutoScaleMode.Font;

            Label heading = new Label();
            heading.Text = Strings.AppearanceHeading;
            heading.Font = new Font(Font, FontStyle.Bold);
            heading.Location = new Point(14, 10);
            heading.AutoSize = true;
            Controls.Add(heading);

            Label hint = new Label();
            hint.Text = Strings.AppearanceHint;
            hint.Location = new Point(16, 236);
            hint.Size = new Size(352, 52);
            Controls.Add(hint);

            _backgroundSlider = AddSlider(Strings.PanelOpacity, 36, 0, 100, BackgroundOpacity, out _backgroundValue);
            _textSlider = AddSlider(Strings.TextOpacity, 108, 0, 100, TextOpacity, out _textValue);
            _sizeSlider = AddSlider(Strings.OverallSize, 180, 60, 250, SizePercent, out _sizeValue);
            _sizeSlider.TickFrequency = 25;
            _sizeSlider.SmallChange = 5;
            _sizeSlider.LargeChange = 10;

            _backgroundSlider.Scroll += OnSliderChanged;
            _textSlider.Scroll += OnSliderChanged;
            _sizeSlider.Scroll += OnSliderChanged;

            Button reset = new Button();
            reset.Text = Strings.ResetDefaults;
            reset.Location = new Point(14, 292);
            reset.Size = new Size(104, 28);
            reset.Click += OnResetClick;
            Controls.Add(reset);

            Button cancel = new Button();
            cancel.Text = Strings.Cancel;
            cancel.Location = new Point(192, 292);
            cancel.Size = new Size(84, 28);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            Button ok = new Button();
            ok.Text = Strings.OK;
            ok.Location = new Point(284, 292);
            ok.Size = new Size(84, 28);
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);

            AcceptButton = ok;
            CancelButton = cancel;

            UpdateValueLabels();
        }

        private TrackBar AddSlider(string caption, int top, int minimum, int maximum, int value, out Label valueLabel)
        {
            Label label = new Label();
            label.Text = caption;
            label.Location = new Point(16, top);
            label.AutoSize = true;
            Controls.Add(label);

            valueLabel = new Label();
            valueLabel.TextAlign = ContentAlignment.MiddleRight;
            valueLabel.Location = new Point(280, top - 2);
            valueLabel.Size = new Size(88, 20);
            Controls.Add(valueLabel);

            TrackBar slider = new TrackBar();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.TickStyle = TickStyle.None;
            slider.Location = new Point(10, top + 20);
            slider.Size = new Size(358, 44);
            slider.AutoSize = false;
            slider.SmallChange = 1;
            slider.LargeChange = 10;
            Controls.Add(slider);
            return slider;
        }

        private void OnSliderChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            BackgroundOpacity = _backgroundSlider.Value;
            TextOpacity = _textSlider.Value;
            SizePercent = _sizeSlider.Value;
            UpdateValueLabels();

            if (_preview != null)
            {
                _preview(BackgroundOpacity, TextOpacity, SizePercent);
            }
        }

        private void UpdateValueLabels()
        {
            _backgroundValue.Text = _backgroundSlider.Value + "%";
            _textValue.Text = _textSlider.Value + "%";
            _sizeValue.Text = _sizeSlider.Value + "%";
        }

        private void OnResetClick(object sender, EventArgs e)
        {
            _loading = true;
            try
            {
                _backgroundSlider.Value = Settings.DefaultBackgroundOpacity;
                _textSlider.Value = Settings.DefaultTextOpacity;
                _sizeSlider.Value = 100;
            }
            finally
            {
                _loading = false;
            }

            BackgroundOpacity = _backgroundSlider.Value;
            TextOpacity = _textSlider.Value;
            SizePercent = _sizeSlider.Value;
            UpdateValueLabels();

            if (_preview != null)
            {
                _preview(BackgroundOpacity, TextOpacity, SizePercent);
            }
        }
    }
}
