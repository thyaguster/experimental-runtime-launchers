namespace NvidiaLauncher;

internal sealed class DarkButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        e.Graphics.Clear(Color.FromArgb(39, 46, 60));
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(164, 176, 194), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

// Windows' disabled checkbox theme draws black text on our dark panels.
internal sealed class DarkCheckBox : CheckBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        var size = (int)(14 * DeviceDpi / 96f);
        var box = new Rectangle(1, (Height - size) / 2, size, size);
        using var fill = new SolidBrush(Checked ? Color.FromArgb(66, 134, 164) : Color.FromArgb(39, 46, 60));
        using var border = new Pen(Color.FromArgb(153, 166, 185));
        e.Graphics.FillRectangle(fill, box);
        e.Graphics.DrawRectangle(border, box);
        if (Checked)
        {
            using var tick = new Pen(Color.FromArgb(232, 237, 245), Math.Max(1.5f, DeviceDpi / 60f));
            e.Graphics.DrawLines(tick, new[] { new Point(box.Left + size / 5, box.Top + size / 2), new Point(box.Left + size * 2 / 5, box.Top + size * 3 / 4), new Point(box.Left + size * 4 / 5, box.Top + size / 4) });
        }
        var text = new Rectangle(size + (int)(8 * DeviceDpi / 96f), 0, Math.Max(0, Width - size - 8), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, text, Enabled ? ForeColor : Color.FromArgb(164, 176, 194), TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, text, ForeColor, BackColor);
    }
}
