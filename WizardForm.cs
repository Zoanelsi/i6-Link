// First-run wizard: connect the cable, find the input with the radio's signal, calibrate, done.
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

class WizardForm : Form
{
    int page;
    readonly Label step, title, body, status;
    readonly Button next, back, extra;
    bool found, scanning;

    public WizardForm()
    {
        Text = "Настройка FlySky FPV";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 380);
        BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 10.5f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        step = Lbl(28, 22, 560, 22, Theme.Dim, 9.5f, false);
        title = Lbl(28, 46, 560, 40, Theme.Fg, 17f, true);
        body = Lbl(28, 96, 564, 150, Theme.Fg, 10.5f, false);
        status = Lbl(28, 250, 564, 56, Theme.Dim, 10.5f, false);
        next = Btn(470, true); next.Click += (o, e) => Next();
        back = Btn(340, false); back.Click += (o, e) => { if (page > 0) Show(page - 1); else Close(); };
        extra = Btn(28, false); extra.Width = 170; extra.Click += (o, e) => Extra();
        AcceptButton = next;
        FormClosing += (o, e) => { if (scanning) e.Cancel = true; };
        Show(0);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }

    Label Lbl(int x, int y, int w, int h, Color c, float pt, bool semibold)
    {
        var l = new Label { Location = new Point(x, y), Size = new Size(w, h), ForeColor = c, Font = new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", pt) };
        Controls.Add(l); return l;
    }
    Button Btn(int x, bool accent)
    {
        var b = new Button { Location = new Point(x, 324), Size = new Size(122, 36) };
        Theme.StyleButton(b, accent); Controls.Add(b); return b;
    }

    void Show(int p)
    {
        page = p;
        status.Text = ""; status.ForeColor = Theme.Dim;
        back.Visible = p > 0 && p < 3; extra.Visible = false; next.Enabled = true;
        step.Text = p == 0 ? "" : "Шаг " + p + " из 3";
        switch (p)
        {
            case 0:
                title.Text = "Добро пожаловать в FlySky FPV";
                body.Text = "Программа превращает пульт FlySky FS-i6 в джойстик для FPV-симуляторов.\n\n" +
                            "Настройка займёт пару минут: найдём вход, к которому подключён пульт, и откалибруем стики.";
                next.Text = "Начать"; back.Visible = true; back.Text = "Пропустить";
                break;
            case 1:
                title.Text = "Подключите пульт";
                body.Text = "1. Вставьте кабель в тренерский разъём на задней стороне пульта.\n" +
                            "2. Другой конец — в микрофонный вход компьютера (или USB-звуковой карты).\n" +
                            "3. Включите пульт.\n\nЗатем нажмите «Найти пульт»: программа сама проверит все входы.";
                next.Text = "Далее"; back.Text = "Назад";
                extra.Text = "Найти пульт"; extra.Visible = true; Theme.StyleButton(extra, !found);
                next.Enabled = found;
                if (found) Say("Пульт найден: " + Program.currentInputName, Theme.Good);
                else if (Program.SelectedInput != null && Program.SignalAlive) { found = true; next.Enabled = true; Say("Пульт уже подключён: " + Program.currentInputName, Theme.Good); }
                break;
            case 2:
                title.Text = "Калибровка стиков";
                body.Text = "Калибровка нужна, чтобы стики работали на весь ход, а центр был точно в центре. Это около минуты: " +
                            "программа подскажет, что делать.\n\nЕсли пульт уже откалиброван, этот шаг можно пропустить.";
                next.Text = "Пропустить"; back.Text = "Назад";
                extra.Text = "Откалибровать"; extra.Visible = true; Theme.StyleButton(extra, true);
                break;
            case 3:
                title.Text = "Готово!";
                body.Text = "В игре откройте настройки управления, выберите джойстик «" + Brand.DeviceName + "» и назначьте оси, двигая стики.\n\n" +
                            "Окно программы можно свернуть: она продолжит работать в трее рядом с часами.\n" +
                            "Этот мастер всегда можно открыть снова через значок в трее.";
                next.Text = "Готово";
                break;
        }
    }

    void Say(string text, Color c) { status.Text = text; status.ForeColor = c; }

    void Next()
    {
        if (page == 0 || page == 1 || page == 2) { Show(page + 1); return; }
        DialogResult = DialogResult.OK; Close();
    }

    void Extra()
    {
        if (page == 1) Scan();
        else if (page == 2)
        {
            using (var f = new CalibForm()) f.ShowDialog(this);
            Show(3);
        }
    }

    // tries every recording input until one carries the radio's signal
    void Scan()
    {
        if (scanning) return;
        scanning = true; extra.Enabled = next.Enabled = back.Enabled = false; found = false;
        string before = Program.SelectedInput;
        new Thread(() =>
        {
            string hit = null;
            var devs = Program.Devices();
            // the current input first: if the signal is already there, no need to switch
            devs.Sort((a, b) => (b.Id == before ? 1 : 0) - (a.Id == before ? 1 : 0));
            foreach (var d in devs)
            {
                var dev = d;
                BeginInvoke((Action)(() => Say("Проверяю: " + dev.Name + "…", Theme.Dim)));
                if (Program.SelectedInput != d.Id) Program.SelectedInput = d.Id;
                Thread.Sleep(600);   // let the old input's last frame expire
                for (int t = 0; t < 20 && hit == null; t++)
                {
                    if (Program.inputOpen && Program.currentInputId == d.Id && Program.SignalAlive) hit = d.Id;
                    else Thread.Sleep(100);
                }
                if (hit != null) break;
            }
            int vol = -1; bool raised = false;
            if (hit != null)
            {
                vol = WasapiCapture.GetVolume(hit);
                if (vol >= 0 && vol < 70 && WasapiCapture.SetVolume(hit, 100)) raised = true;
            }
            else if (Program.SelectedInput != before) Program.SelectedInput = before;
            BeginInvoke((Action)(() =>
            {
                scanning = false; extra.Enabled = back.Enabled = true;
                found = hit != null; next.Enabled = found; Theme.StyleButton(extra, !found);
                if (found) Say("Пульт найден: " + Program.currentInputName + (raised ? "\nГромкость этого входа была " + vol + "%, поставил 100%." : ""), Theme.Good);
                else Say("Сигнал не найден. Проверьте, что пульт включён, а кабель вставлен в микрофонный вход, и нажмите «Найти пульт» ещё раз.", Theme.Bad);
            }));
        }) { IsBackground = true }.Start();
    }
}
