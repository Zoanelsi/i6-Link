// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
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
        Text = L.T("Настройка i6 Link", "i6 Link setup");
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
        step.Text = p == 0 ? "" : L.T("Шаг ", "Step ") + p + L.T(" из 3", " of 3");
        switch (p)
        {
            case 0:
                title.Text = L.T("Добро пожаловать в i6 Link", "Welcome to i6 Link");
                body.Text = L.T("Программа превращает пульт FlySky FS-i6 в джойстик для FPV-симуляторов.\n\n", "This program turns your FlySky FS-i6 radio into a joystick for FPV simulators.\n\n") +
                            L.T("Настройка займёт пару минут: найдём вход, к которому подключён пульт, и откалибруем стики.", "Setup takes a couple of minutes: we'll find the input the radio is plugged into and calibrate the sticks.");
                next.Text = L.T("Начать", "Start"); back.Visible = true; back.Text = L.T("Пропустить", "Skip");
                break;
            case 1:
                title.Text = L.T("Подключите пульт", "Connect the radio");
                body.Text = L.T("1. Вставьте кабель в тренерский разъём на задней стороне пульта.\n", "1. Plug the cable into the trainer port on the back of the radio.\n") +
                            L.T("2. Другой конец — в микрофонный вход компьютера (или USB-звуковой карты).\n", "2. Plug the other end into the computer's microphone input (or a USB sound card).\n") +
                            L.T("3. Включите пульт.\n\nЗатем нажмите «Найти пульт»: программа сама проверит все входы.", "3. Turn on the radio.\n\nThen press “Find radio”: the program checks all inputs by itself.");
                next.Text = L.T("Далее", "Next"); back.Text = L.T("Назад", "Back");
                extra.Text = L.T("Найти пульт", "Find radio"); extra.Visible = true; Theme.StyleButton(extra, !found);
                next.Enabled = found;
                if (found) Say(L.T("Пульт найден: ", "Radio found: ") + Program.currentInputName, Theme.Good);
                else if (Program.SelectedInput != null && Program.SignalAlive) { found = true; next.Enabled = true; Say(L.T("Пульт уже подключён: ", "Radio already connected: ") + Program.currentInputName, Theme.Good); }
                break;
            case 2:
                title.Text = L.T("Калибровка стиков", "Stick calibration");
                body.Text = L.T("Калибровка нужна, чтобы стики работали на весь ход, а центр был точно в центре. Это около минуты: ", "Calibration makes the sticks use their full travel with the center exactly in the middle. It takes about a minute: ") +
                            L.T("программа подскажет, что делать.\n\nЕсли пульт уже откалиброван, этот шаг можно пропустить.", "the program tells you what to do.\n\nIf the radio is already calibrated, you can skip this step.");
                next.Text = L.T("Пропустить", "Skip"); back.Text = L.T("Назад", "Back");
                extra.Text = L.T("Откалибровать", "Calibrate"); extra.Visible = true; Theme.StyleButton(extra, true);
                break;
            case 3:
                title.Text = L.T("Готово!", "Done!");
                body.Text = L.T("В игре откройте настройки управления, выберите джойстик «", "In the game, open the control settings, choose the “") + Brand.DeviceName + L.T("» и назначьте оси, двигая стики.\n\n", "” joystick and assign the axes by moving the sticks.\n\n") +
                            L.T("Окно программы можно свернуть: она продолжит работать в трее рядом с часами.\n", "You can minimize the window: the program keeps running in the tray next to the clock.\n") +
                            L.T("Этот мастер всегда можно открыть снова через значок в трее.", "You can open this wizard again any time from the tray icon.");
                next.Text = L.T("Готово", "Done");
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
                BeginInvoke((Action)(() => Say(L.T("Проверяю: ", "Checking: ") + dev.Name + "…", Theme.Dim)));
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
                if (found) Say(L.T("Пульт найден: ", "Radio found: ") + Program.currentInputName + (raised ? L.T("\nГромкость этого входа была ", "\nThis input's volume was ") + vol + L.T("%, поставил 100%.", "%, set it to 100%.") : ""), Theme.Good);
                else Say(L.T("Сигнал не найден. Проверьте, что пульт включён, а кабель вставлен в микрофонный вход, и нажмите «Найти пульт» ещё раз.", "No signal found. Make sure the radio is on and the cable is in the microphone input, then press “Find radio” again."), Theme.Bad);
            }));
        }) { IsBackground = true }.Start();
    }
}
