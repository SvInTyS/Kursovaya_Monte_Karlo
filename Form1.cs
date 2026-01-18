using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace kursovaya
{
    public partial class Form1 : Form
    {
        // Один генератор на всё приложение (важно для корректной случайности при повторных запусках)
        private readonly Random _rand = new Random();

        // ====== Математика варианта ======
        // I(a,b) = ∫_{-∞}^{∞} sin(ax) cos(bx) * exp(-3(x+1)^2) dx
        //
        // Приводим exp(-3(x+1)^2) к виду exp(-(x-μ)^2/(2σ^2)):
        //   -3(x+1)^2 = -(x-(-1))^2/(2σ^2)  =>  1/(2σ^2) = 3  =>  σ^2 = 1/6  =>  σ = 1/sqrt(6)
        //
        // Значит X ~ N(μ=-1, σ=1/sqrt(6))
        private const double Mu = -1.0;
        private static readonly double Sigma = 1.0 / Math.Sqrt(6.0);

        // ====== UI (создаём кодом) ======
        private SplitContainer _mainSplit;        // слева ввод, справа вывод
        private SplitContainer _rightSplit;       // сверху результаты, снизу график

        private TableLayoutPanel _resultsTable;   // 2 колонки: МК и Проверка
        private GroupBox _mcGroup, _exactGroup;
        private RichTextBox _mcBox, _exactBox;

        private FlowLayoutPanel _leftControls;    // контейнер слева (ввод + режим + кнопки)
        private FlowLayoutPanel _buttonsRow;

        private ToolTip _toolTip;

        private Label _chartCaption;
        private ComboBox _chartViewCombo;
        private Chart _chart;

        private Button _btnCalc, _btnClear, _btnTheme, _btnFullscreen;

        // "ползунок" режима: 0 = Монте-Карло, 1 = Только точное
        private TrackBar _modeSwitch;
        private Label _modeLeft, _modeRight;

        private bool _darkMode = false;

        // хранение последнего МК для сравнения с точным
        private bool _hasLastMc;
        private double _lastA, _lastB, _lastMc, _lastMcErr;

        private enum CalcMode { MonteCarlo = 0, ExactOnly = 1 }
        private enum ChartView { Both, IntegrandOnly, ConvergenceOnly }

        public Form1()
        {
            InitializeComponent();

            // Подписи на вводах из Designer
            label1.Text = "a";
            label2.Text = "b";
            label3.Text = "N (испытаний)";

            BuildUi();
            ApplyTheme();
        }

        private void BuildUi()
        {
            SuspendLayout();

            Text = "Монте-Карло: интеграл на (-∞,∞)";
            MinimumSize = new Size(1050, 650);

            // ToolTip (нормальные подсказки)
            _toolTip = new ToolTip
            {
                AutoPopDelay = 15000,
                InitialDelay = 400,
                ReshowDelay = 200,
                ShowAlways = true,
                IsBalloon = true
            };

            // Плейсхолдеры (если есть PlaceholderText) + ToolTip
            SetPlaceholderSafe(textBox1, "Введите a (например 1.5)");
            SetPlaceholderSafe(textBox2, "Введите b (например 2)");
            SetPlaceholderSafe(textBox3, "Введите N (например 200000)");

            _toolTip.SetToolTip(textBox1, "Параметр a в sin(a·x). Можно дробный.");
            _toolTip.SetToolTip(textBox2, "Параметр b в cos(b·x). Можно дробный.");
            _toolTip.SetToolTip(textBox3, "Число испытаний N (чем больше — тем точнее; ошибка ~ 1/√N).");

            // ====== Главный SplitContainer ======
            _mainSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 6,
                FixedPanel = FixedPanel.Panel1,
                Panel1MinSize = 300,
                SplitterDistance = 320
            };
            Controls.Add(_mainSplit);

            // ====== СЛЕВА: контейнер для ввода и кнопок ======
            _leftControls = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(14),
                AutoScroll = true
            };
            _mainSplit.Panel1.Controls.Add(_leftControls);

            // Переносим designer-контролы в наш контейнер (чтобы всё было “красиво кодом”)
            ReparentTo(_leftControls, label1, textBox1, label2, textBox2, label3, textBox3);

            // Немного красоты ввода
            SetInputStyle(label1, textBox1);
            SetInputStyle(label2, textBox2);
            SetInputStyle(label3, textBox3);

            // ====== Режим расчёта (ползунок) ======
            var modeGroup = new GroupBox { Text = "Режим расчёта", Width = 270, Height = 90 };
            var modePanel = new Panel { Dock = DockStyle.Fill };

            _modeLeft = new Label { Text = "МК", AutoSize = true, Left = 12, Top = 30 };
            _modeRight = new Label { Text = "Точное", AutoSize = true, Top = 30 };

            _modeSwitch = new TrackBar
            {
                Minimum = 0,
                Maximum = 1,
                Value = 0,
                TickStyle = TickStyle.None,
                SmallChange = 1,
                LargeChange = 1,
                Width = 130,
                Left = 60,
                Top = 22
            };
            _modeSwitch.ValueChanged += (_, __) => OnModeChanged();

            // Правую подпись поставим после TrackBar
            _modeRight.Left = _modeSwitch.Left + _modeSwitch.Width + 10;

            _toolTip.SetToolTip(_modeSwitch,
                "МК: считает оценку Монте-Карло + ошибку + сравнение с точным.\n" +
                "Точное: считает только формулу (быстро), без случайных испытаний.");

            modePanel.Controls.Add(_modeLeft);
            modePanel.Controls.Add(_modeSwitch);
            modePanel.Controls.Add(_modeRight);
            modeGroup.Controls.Add(modePanel);
            _leftControls.Controls.Add(modeGroup);

            // ====== Кнопки ======
            _buttonsRow = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Width = 270,
                Height = 230,
                Margin = new Padding(0, 10, 0, 0)
            };
            _leftControls.Controls.Add(_buttonsRow);

            _btnCalc = MakeButton("Рассчитать", BtnCalc_Click);
            _btnClear = MakeButton("Очистить", BtnClear_Click);
            _btnTheme = MakeButton("Тёмная тема", BtnTheme_Click);
            _btnFullscreen = MakeButton("График во весь экран", BtnFullscreen_Click);

            _toolTip.SetToolTip(_btnCalc, "Выполнить расчёт согласно выбранному режиму.");
            _toolTip.SetToolTip(_btnFullscreen, "Открыть график в отдельном окне на весь экран.");

            _buttonsRow.Controls.Add(_btnCalc);
            _buttonsRow.Controls.Add(_btnClear);
            _buttonsRow.Controls.Add(_btnTheme);
            _buttonsRow.Controls.Add(_btnFullscreen);

            // ====== СПРАВА: результаты + график ======
            _rightSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6,

                // Раньше верх был огромный. Делаем в ~2.5 раза меньше.
                // Было ~190 -> станет ~80–90.
                SplitterDistance = 85,
                Panel1MinSize = 75
            };
            _mainSplit.Panel2.Controls.Add(_rightSplit);

            // ----- Верх: два маленьких окна (МК и Проверка) -----
            _resultsTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(10)
            };
            _resultsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _resultsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _rightSplit.Panel1.Controls.Add(_resultsTable);

            _mcGroup = new GroupBox { Text = "Монте-Карло", Dock = DockStyle.Fill };
            _exactGroup = new GroupBox { Text = "Проверка (точное)", Dock = DockStyle.Fill };

            _mcBox = MakeReadOnlyBox(compact: true);
            _exactBox = MakeReadOnlyBox(compact: true);

            _mcGroup.Controls.Add(_mcBox);
            _exactGroup.Controls.Add(_exactBox);

            _resultsTable.Controls.Add(_mcGroup, 0, 0);
            _resultsTable.Controls.Add(_exactGroup, 1, 0);

            // ----- Низ: панель управления графиком + график -----
            var chartHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
            _rightSplit.Panel2.Controls.Add(chartHost);

            // верхняя строка: подпись + переключатель вида
            var chartTopRow = new Panel { Dock = DockStyle.Top, Height = 32 };
            chartHost.Controls.Add(chartTopRow);

            _chartCaption = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "График: интегранд и/или сходимость оценки"
            };
            chartTopRow.Controls.Add(_chartCaption);

            _chartViewCombo = new ComboBox
            {
                Dock = DockStyle.Right,
                Width = 190,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _chartViewCombo.Items.AddRange(new object[]
            {
                "Оба",
                "Только интегранд",
                "Только сходимость"
            });
            _chartViewCombo.SelectedIndex = 0;
            _chartViewCombo.SelectedIndexChanged += (_, __) =>
            {
                ApplyChartView(GetSelectedChartView());
            };
            _toolTip.SetToolTip(_chartViewCombo, "Переключение отображаемой части графика.");
            chartTopRow.Controls.Add(_chartViewCombo);

            _chart = new Chart { Dock = DockStyle.Fill };
            chartHost.Controls.Add(_chart);

            SetupChartAreasAndSeries();

            // первичный вид
            ApplyChartView(ChartView.Both);

            ResumeLayout();
        }

        // ====== Ввод/режим/кнопки ======

        private void OnModeChanged()
        {
            var mode = (CalcMode)_modeSwitch.Value;

            // В режиме "Точное" N не нужен
            textBox3.Enabled = (mode == CalcMode.MonteCarlo);

            // В "Точное" сходимость бессмысленна -> фиксируем вид на интегранд
            if (mode == CalcMode.ExactOnly)
            {
                _chartViewCombo.SelectedIndex = 1; // Только интегранд
                _chartViewCombo.Enabled = false;
            }
            else
            {
                _chartViewCombo.Enabled = true;
            }

            _mcBox.Clear();
            _exactBox.Clear();
            ClearChart();
        }

        private void BtnCalc_Click(object sender, EventArgs e)
        {
            var mode = (CalcMode)_modeSwitch.Value;

            if (!TryReadAB(out double a, out double b)) return;

            if (mode == CalcMode.ExactOnly)
            {
                // Только точное: быстро, без N
                _hasLastMc = false;
                _mcBox.Clear();

                FillExactPanel(a, b, compareWithMc: false);

                PlotIntegrand(a, b);
                // сходимость не строим
                ClearConvergenceSeries();
                return;
            }

            // Monte-Carlo режим: нужен N
            if (!TryReadN(out int trials)) return;

            // ====== Монте-Карло оценка ======
            // Идея:
            //   I = ∫ g(x) * exp(-3(x+1)^2) dx
            // где g(x)=sin(ax)cos(bx)
            //
            // Пусть X~N(μ,σ), где μ=-1, σ=1/sqrt(6).
            // Плотность:
            //   p(x)=1/(σ√(2π)) * exp(-(x-μ)^2/(2σ^2))
            //
            // Но exp(-3(x+1)^2) = exp(-(x-μ)^2/(2σ^2))
            // => exp(-3(x+1)^2) = σ√(2π) * p(x)
            //
            // Тогда:
            //   I = ∫ g(x) * (σ√(2π) p(x)) dx = σ√(2π) * E[g(X)]
            //
            // Оценка:
            //   I_hat = σ√(2π) * (1/N) Σ g(Xi)
            //
            // Ошибка (3σ):
            //   Δ ≈ 3 * σ√(2π) * s_g / √N
            var (mc, err, conv) = CalculateIntegralWithConvergence(a, b, trials);

            _hasLastMc = true;
            _lastA = a; _lastB = b; _lastMc = mc; _lastMcErr = err;

            _mcBox.Clear();
            _mcBox.AppendText($"Î (МК) = {mc:0.#####}\n");
            _mcBox.AppendText($"Δ (3σ) = {err:0.#####}\n");
            _mcBox.AppendText($"Интервал: [{mc - err:0.#####}; {mc + err:0.#####}]");

            // ====== Точное + сравнение ======
            FillExactPanel(a, b, compareWithMc: true);

            // ====== Графики ======
            PlotIntegrand(a, b);
            PlotConvergence(conv, ExactIntegral(a, b));

            ApplyChartView(GetSelectedChartView());
        }

        private void BtnClear_Click(object sender, EventArgs e)
        {
            textBox1.Clear();
            textBox2.Clear();
            textBox3.Clear();

            _mcBox.Clear();
            _exactBox.Clear();

            _hasLastMc = false;

            ClearChart();
        }

        private void BtnTheme_Click(object sender, EventArgs e)
        {
            _darkMode = !_darkMode;
            _btnTheme.Text = _darkMode ? "Светлая тема" : "Тёмная тема";
            ApplyTheme();
        }

        private void BtnFullscreen_Click(object sender, EventArgs e)
        {
            using var fs = new FullScreenChartForm(_chart, _darkMode);
            fs.ShowDialog(this);
        }

        // ====== Chart setup / view ======

        private void SetupChartAreasAndSeries()
        {
            _chart.ChartAreas.Clear();
            _chart.Series.Clear();
            _chart.Legends.Clear();

            var area1 = new ChartArea("IntegrandArea");
            var area2 = new ChartArea("ConvergenceArea");

            // Позиции будем менять в ApplyChartView()
            _chart.ChartAreas.Add(area1);
            _chart.ChartAreas.Add(area2);

            // Умные форматы (без лишних нулей)
            area1.AxisX.LabelStyle.Format = "0.##";
            area1.AxisY.LabelStyle.Format = "0.####";
            area2.AxisX.LabelStyle.Format = "0";
            area2.AxisY.LabelStyle.Format = "0.#####";

            area1.AxisX.Title = "x";
            area1.AxisY.Title = "f(x)";
            area2.AxisX.Title = "N";
            area2.AxisY.Title = "Î(N)";

            _chart.Series.Add(new Series("Интегранд")
            {
                ChartType = SeriesChartType.Line,
                BorderWidth = 2,
                ChartArea = "IntegrandArea"
            });

            _chart.Series.Add(new Series("Î(N)")
            {
                ChartType = SeriesChartType.Line,
                BorderWidth = 2,
                ChartArea = "ConvergenceArea"
            });

            _chart.Series.Add(new Series("Î(N)+Δ")
            {
                ChartType = SeriesChartType.Line,
                BorderWidth = 1,
                BorderDashStyle = ChartDashStyle.Dash,
                ChartArea = "ConvergenceArea"
            });

            _chart.Series.Add(new Series("Î(N)-Δ")
            {
                ChartType = SeriesChartType.Line,
                BorderWidth = 1,
                BorderDashStyle = ChartDashStyle.Dash,
                ChartArea = "ConvergenceArea"
            });

            _chart.Series.Add(new Series("Точное I")
            {
                ChartType = SeriesChartType.Line,
                BorderWidth = 2,
                BorderDashStyle = ChartDashStyle.Dot,
                ChartArea = "ConvergenceArea"
            });

            _chart.Legends.Add(new Legend());
            _chart.Palette = ChartColorPalette.Bright;
        }

        private ChartView GetSelectedChartView()
        {
            return _chartViewCombo.SelectedIndex switch
            {
                1 => ChartView.IntegrandOnly,
                2 => ChartView.ConvergenceOnly,
                _ => ChartView.Both
            };
        }

        private void ApplyChartView(ChartView view)
        {
            // В режиме ExactOnly принудительно держим IntegrandOnly
            if ((CalcMode)_modeSwitch.Value == CalcMode.ExactOnly)
                view = ChartView.IntegrandOnly;

            var area1 = _chart.ChartAreas["IntegrandArea"];
            var area2 = _chart.ChartAreas["ConvergenceArea"];

            void SetSeriesVisible(string name, bool visible) => _chart.Series[name].Enabled = visible;

            if (view == ChartView.Both)
            {
                area1.Position = new ElementPosition(0, 0, 100, 48);
                area2.Position = new ElementPosition(0, 52, 100, 48);

                SetSeriesVisible("Интегранд", true);

                SetSeriesVisible("Î(N)", true);
                SetSeriesVisible("Î(N)+Δ", true);
                SetSeriesVisible("Î(N)-Δ", true);
                SetSeriesVisible("Точное I", true);

                _chartCaption.Text = "Оба графика: интегранд (сверху) и сходимость оценки (снизу)";
            }
            else if (view == ChartView.IntegrandOnly)
            {
                area1.Position = new ElementPosition(0, 0, 100, 95);
                area2.Position = new ElementPosition(0, 0, 0, 0);

                SetSeriesVisible("Интегранд", true);

                SetSeriesVisible("Î(N)", false);
                SetSeriesVisible("Î(N)+Δ", false);
                SetSeriesVisible("Î(N)-Δ", false);
                SetSeriesVisible("Точное I", false);

                _chartCaption.Text = "Только интегранд: f(x)=sin(ax)cos(bx)e^{-3(x+1)^2}";
            }
            else // ConvergenceOnly
            {
                area1.Position = new ElementPosition(0, 0, 0, 0);
                area2.Position = new ElementPosition(0, 0, 100, 95);

                SetSeriesVisible("Интегранд", false);

                SetSeriesVisible("Î(N)", true);
                SetSeriesVisible("Î(N)+Δ", true);
                SetSeriesVisible("Î(N)-Δ", true);
                SetSeriesVisible("Точное I", true);

                _chartCaption.Text = "Только сходимость: Î(N) и границы ±Δ(N) + линия точного I";
            }
        }

        private void ClearChart()
        {
            foreach (var s in _chart.Series)
                s.Points.Clear();
        }

        private void ClearConvergenceSeries()
        {
            _chart.Series["Î(N)"].Points.Clear();
            _chart.Series["Î(N)+Δ"].Points.Clear();
            _chart.Series["Î(N)-Δ"].Points.Clear();
            _chart.Series["Точное I"].Points.Clear();
        }

        // ====== Математика (подробно) ======

        /// <summary>
        /// g(x) = sin(a·x)cos(b·x)
        /// Это "не-гауссова" часть интегранда.
        /// </summary>
        private static double G(double x, double a, double b)
            => Math.Sin(a * x) * Math.Cos(b * x);

        /// <summary>
        /// Исходный интегранд:
        /// f(x) = g(x) * exp(-3(x+1)^2)
        /// </summary>
        private static double Integrand(double x, double a, double b)
        {
            double gauss = Math.Exp(-3.0 * (x + 1.0) * (x + 1.0));
            return G(x, a, b) * gauss;
        }

        /// <summary>
        /// Точное значение интеграла (контрольная формула):
        /// I = -(sqrt(pi/3)/2) * [ sin(a+b)*exp(-(a+b)^2/12) + sin(a-b)*exp(-(a-b)^2/12) ]
        ///
        /// Эту формулу удобно использовать в отчёте в разделе "Исследование результатов":
        /// сравнение МК и точного + попадание точного в доверительный интервал МК.
        /// </summary>
        private static double ExactIntegral(double a, double b)
        {
            double k1 = a + b;
            double k2 = a - b;
            double c = -0.5 * Math.Sqrt(Math.PI / 3.0);

            return c * (Math.Sin(k1) * Math.Exp(-(k1 * k1) / 12.0)
                      + Math.Sin(k2) * Math.Exp(-(k2 * k2) / 12.0));
        }

        /// <summary>
        /// Возвращает:
        /// - оценку интеграла Î
        /// - оценку ошибки Δ (3σ)
        /// - точки (n, Î(n), Δ(n)) для графика сходимости
        ///
        /// Важный момент:
        /// мы НЕ интегрируем напрямую exp(-3(x+1)^2), а используем важностное выборочное интегрирование
        /// по нормальному распределению X~N(μ,σ), совпадающему с гауссианой.
        ///
        /// Тогда:
        ///   exp(-3(x+1)^2) = σ√(2π) p(x), где p(x) - плотность N(μ,σ)
        /// и
        ///   I = ∫ g(x) exp(-3(x+1)^2) dx = σ√(2π) E[g(X)].
        /// </summary>
        private (double integral, double error, List<(int n, double ihat, double err)> conv)
            CalculateIntegralWithConvergence(double a, double b, int trials)
        {
            // множитель σ√(2π) из вывода выше
            double factor = Math.Sqrt(2.0 * Math.PI) * Sigma;

            // Welford (онлайн-оценка среднего и дисперсии g(X))
            // mean = среднее g(X)
            // m2   = сумма квадратов отклонений для дисперсии
            int n = 0;
            double mean = 0.0;
            double m2 = 0.0;

            // чтобы график не был тяжёлый — берем ~70 точек
            int targetPoints = 70;
            int step = Math.Max(1, trials / targetPoints);

            var conv = new List<(int n, double ihat, double err)>();

            for (int i = 1; i <= trials; i++)
            {
                // Генерируем Xi ~ N(μ,σ)
                double x = BoxMuller(_rand, Mu, Sigma);

                // Считаем g(Xi)
                double gx = G(x, a, b);

                // Обновление Welford
                n++;
                double delta = gx - mean;
                mean += delta / n;
                double delta2 = gx - mean;
                m2 += delta * delta2;

                // Периодически сохраняем точки сходимости
                if (i % step == 0 || i == trials)
                {
                    // Выборочная дисперсия g(X):
                    // s^2 = m2/(n-1)
                    double var = (n > 1) ? (m2 / (n - 1)) : 0.0;
                    double std = Math.Sqrt(Math.Max(0.0, var));

                    // Î(n) = factor * mean(g)
                    double ihat = factor * mean;

                    // Δ(n) ≈ 3 * factor * std(g)/sqrt(n)
                    double err = (n > 1) ? 3.0 * factor * (std / Math.Sqrt(n)) : 0.0;

                    conv.Add((n, ihat, err));
                }
            }

            // финальные значения
            double finalVar = (n > 1) ? (m2 / (n - 1)) : 0.0;
            double finalStd = Math.Sqrt(Math.Max(0.0, finalVar));

            double integral = factor * mean;
            double error = (n > 1) ? 3.0 * factor * (finalStd / Math.Sqrt(n)) : 0.0;

            return (integral, error, conv);
        }

        /// <summary>
        /// Генерация N(μ,σ) методом Бокса–Мюллера:
        /// Z ~ N(0,1), X = μ + σZ
        /// </summary>
        private static double BoxMuller(Random rand, double mean, double sigma)
        {
            double u1 = 1.0 - rand.NextDouble();
            double u2 = 1.0 - rand.NextDouble();
            double z0 = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            return mean + z0 * sigma;
        }

        // ====== Графики ======

        private void PlotIntegrand(double a, double b)
        {
            var s = _chart.Series["Интегранд"];
            s.Points.Clear();

            // Рисуем на μ ± 6σ: там почти вся масса гауссианы
            double xMin = Mu - 6.0 * Sigma;
            double xMax = Mu + 6.0 * Sigma;

            int points = 650;
            for (int i = 0; i < points; i++)
            {
                double x = xMin + (xMax - xMin) * i / (points - 1);
                s.Points.AddXY(x, Integrand(x, a, b));
            }
        }

        private void PlotConvergence(List<(int n, double ihat, double err)> conv, double exact)
        {
            var sI = _chart.Series["Î(N)"];
            var sU = _chart.Series["Î(N)+Δ"];
            var sL = _chart.Series["Î(N)-Δ"];
            var sE = _chart.Series["Точное I"];

            sI.Points.Clear();
            sU.Points.Clear();
            sL.Points.Clear();
            sE.Points.Clear();

            foreach (var (n, ihat, err) in conv)
            {
                sI.Points.AddXY(n, ihat);
                sU.Points.AddXY(n, ihat + err);
                sL.Points.AddXY(n, ihat - err);
                sE.Points.AddXY(n, exact);
            }
        }

        // ====== Панель проверки ======

        private void FillExactPanel(double a, double b, bool compareWithMc)
        {
            double exact = ExactIntegral(a, b);

            _exactBox.Clear();
            _exactBox.AppendText($"Точное I = {exact:0.#####}\n");

            if (compareWithMc && _hasLastMc && a == _lastA && b == _lastB)
            {
                double absDiff = Math.Abs(_lastMc - exact);
                _exactBox.AppendText($"|МК − точн| = {absDiff:0.#####}\n");

                bool inside = (exact >= _lastMc - _lastMcErr) && (exact <= _lastMc + _lastMcErr);
                _exactBox.AppendText($"Точное в [Î−Δ; Î+Δ]?  {(inside ? "ДА" : "НЕТ")}");
            }
            else
            {
                _exactBox.AppendText("(Сравнение с МК отключено режимом или МК не считали)");
            }
        }

        // ====== Парсинг ======

        private bool TryReadAB(out double a, out double b)
        {
            a = b = 0;

            if (!TryParseDouble(textBox1.Text, out a))
            {
                MessageBox.Show("Некорректное значение a", "Ошибка ввода");
                return false;
            }

            if (!TryParseDouble(textBox2.Text, out b))
            {
                MessageBox.Show("Некорректное значение b", "Ошибка ввода");
                return false;
            }

            return true;
        }

        private bool TryReadN(out int trials)
        {
            trials = 0;

            if (!int.TryParse(textBox3.Text, out trials) || trials <= 1)
            {
                MessageBox.Show("N должно быть целым числом > 1", "Ошибка ввода");
                return false;
            }

            return true;
        }

        private static bool TryParseDouble(string s, out double value)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        // ====== Тема ======

        private void ApplyTheme()
        {
            Color bg = _darkMode ? Color.FromArgb(26, 26, 28) : SystemColors.Control;
            Color panel = _darkMode ? Color.FromArgb(34, 34, 38) : Color.White;
            Color text = _darkMode ? Color.Gainsboro : Color.Black;
            Color subtle = _darkMode ? Color.FromArgb(60, 60, 66) : Color.FromArgb(220, 220, 220);

            BackColor = bg;
            ForeColor = text;

            ApplyThemeRecursive(this, panel, text, subtle);
            StyleChart(_chart, _darkMode);
        }

        private void ApplyThemeRecursive(Control root, Color panel, Color text, Color subtle)
        {
            foreach (Control c in root.Controls)
            {
                if (c is GroupBox)
                {
                    c.ForeColor = text;
                    c.BackColor = panel;
                }
                else if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is SplitContainer)
                {
                    c.BackColor = panel;
                }
                else if (c is Button b)
                {
                    b.BackColor = _darkMode ? Color.FromArgb(50, 50, 56) : SystemColors.Control;
                    b.ForeColor = text;
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = subtle;
                }
                else if (c is TextBox tb)
                {
                    tb.BackColor = _darkMode ? Color.FromArgb(40, 40, 46) : Color.White;
                    tb.ForeColor = text;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is RichTextBox rtb)
                {
                    rtb.BackColor = _darkMode ? Color.FromArgb(40, 40, 46) : Color.White;
                    rtb.ForeColor = text;
                    rtb.BorderStyle = BorderStyle.None;
                }
                else if (c is Label)
                {
                    c.ForeColor = text;
                    c.BackColor = Color.Transparent;
                }

                ApplyThemeRecursive(c, panel, text, subtle);
            }
        }

        private static void StyleChart(Chart chart, bool dark)
        {
            if (chart == null) return;

            Color bg = dark ? Color.FromArgb(34, 34, 38) : Color.White;
            Color grid = dark ? Color.FromArgb(70, 70, 78) : Color.FromArgb(220, 220, 220);
            Color text = dark ? Color.Gainsboro : Color.Black;
            Color axis = dark ? Color.FromArgb(160, 160, 168) : Color.Black;

            chart.BackColor = bg;

            foreach (var area in chart.ChartAreas)
            {
                area.BackColor = bg;

                area.AxisX.LabelStyle.ForeColor = text;
                area.AxisY.LabelStyle.ForeColor = text;
                area.AxisX.TitleForeColor = text;
                area.AxisY.TitleForeColor = text;

                area.AxisX.LineColor = axis;
                area.AxisY.LineColor = axis;

                area.AxisX.MajorGrid.LineColor = grid;
                area.AxisY.MajorGrid.LineColor = grid;
            }

            foreach (var legend in chart.Legends)
            {
                legend.BackColor = bg;
                legend.ForeColor = text;
            }
        }

        // ====== UI helpers ======

        private static void ReparentTo(Control parent, params Control[] controls)
        {
            foreach (var c in controls)
            {
                c.Parent?.Controls.Remove(c);
                parent.Controls.Add(c);

                // чтобы FlowLayoutPanel корректно располагал
                c.Margin = new Padding(0, 6, 0, 0);
            }
        }

        private static void SetInputStyle(Label label, TextBox box)
        {
            label.AutoSize = true;
            label.Margin = new Padding(0, 6, 0, 0);

            box.Width = 270;
            box.Margin = new Padding(0, 4, 0, 0);
        }

        private static Button MakeButton(string text, EventHandler onClick)
        {
            var b = new Button
            {
                Text = text,
                Width = 270,
                Height = 36,
                Margin = new Padding(0, 8, 0, 0)
            };
            b.Click += onClick;
            return b;
        }

        private static RichTextBox MakeReadOnlyBox(bool compact)
        {
            return new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", compact ? 9f : 10f),
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
        }

        // Ставим PlaceholderText если свойство существует (без зависимости от версии WinForms)
        private static void SetPlaceholderSafe(TextBox tb, string text)
        {
            try
            {
                var prop = tb.GetType().GetProperty("PlaceholderText", BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.CanWrite)
                    prop.SetValue(tb, text);
            }
            catch
            {
                // если нет PlaceholderText (старый WinForms) — просто молча игнорируем
            }
        }
    }

    /// <summary>
    /// Окно полноэкранного графика: делает КОПИЮ Chart (контрол нельзя просто так “перенести”).
    /// </summary>
    internal sealed class FullScreenChartForm : Form
    {
        public FullScreenChartForm(Chart source, bool darkMode)
        {
            Text = "График — полноэкранный режим";
            WindowState = FormWindowState.Maximized;

            var topBar = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(12) };
            var closeBtn = new Button { Text = "Закрыть", AutoSize = true };
            closeBtn.Click += (_, __) => Close();
            topBar.Controls.Add(closeBtn);

            Controls.Add(CloneChart(source, darkMode));
            Controls.Add(topBar);
        }

        private static Chart CloneChart(Chart src, bool darkMode)
        {
            var dst = new Chart { Dock = DockStyle.Fill, Palette = src.Palette };

            foreach (ChartArea a in src.ChartAreas)
            {
                var na = new ChartArea(a.Name) { Position = a.Position };

                na.AxisX.Title = a.AxisX.Title;
                na.AxisY.Title = a.AxisY.Title;
                na.AxisX.LabelStyle.Format = a.AxisX.LabelStyle.Format;
                na.AxisY.LabelStyle.Format = a.AxisY.LabelStyle.Format;

                dst.ChartAreas.Add(na);
            }

            foreach (Series s in src.Series)
            {
                var ns = new Series(s.Name)
                {
                    ChartType = s.ChartType,
                    BorderWidth = s.BorderWidth,
                    BorderDashStyle = s.BorderDashStyle,
                    ChartArea = s.ChartArea,
                    Enabled = s.Enabled
                };

                foreach (var p in s.Points)
                    ns.Points.Add(new DataPoint(p.XValue, p.YValues));

                dst.Series.Add(ns);
            }

            foreach (Legend l in src.Legends)
                dst.Legends.Add(new Legend(l.Name));

            // стиль графика под тему
            ApplyChartTheme(dst, darkMode);

            return dst;
        }

        private static void ApplyChartTheme(Chart chart, bool dark)
        {
            Color bg = dark ? Color.FromArgb(34, 34, 38) : Color.White;
            Color grid = dark ? Color.FromArgb(70, 70, 78) : Color.FromArgb(220, 220, 220);
            Color text = dark ? Color.Gainsboro : Color.Black;
            Color axis = dark ? Color.FromArgb(160, 160, 168) : Color.Black;

            chart.BackColor = bg;

            foreach (var area in chart.ChartAreas)
            {
                area.BackColor = bg;
                area.AxisX.LabelStyle.ForeColor = text;
                area.AxisY.LabelStyle.ForeColor = text;
                area.AxisX.TitleForeColor = text;
                area.AxisY.TitleForeColor = text;
                area.AxisX.LineColor = axis;
                area.AxisY.LineColor = axis;
                area.AxisX.MajorGrid.LineColor = grid;
                area.AxisY.MajorGrid.LineColor = grid;
            }

            foreach (var legend in chart.Legends)
            {
                legend.BackColor = bg;
                legend.ForeColor = text;
            }
        }
    }
}
