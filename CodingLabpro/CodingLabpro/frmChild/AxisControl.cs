using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodingLabpro.CommandDevice;
using CodingLabpro.Models;
using CodingLabpro.Properties;
using CodingLabpro.Tracking_scan;
using Ivi.Visa;
using NPOI.POIFS.Crypt.Dsig;
using NPOI.SS.Formula.Eval;
using NPOI.SS.Formula.Functions;
using NPOI.Util;
using static CodingLabpro.Tracking_scan.ScanSettings;


namespace CodingLabpro.frmChild
{
    public partial class AxisControl : UserControl
    {
        private readonly Ivi.Visa.Interop.FormattedIO488 myMMC;
        private readonly SerialPort mySerialPort;
        private readonly Ivi.Visa.Interop.FormattedIO488 myDMM;
        private string StepMotor_Selected;
        private string ValueProcessX;
        private string ValueProcessY;
        private string ValueNegativeX;
        private int ValueTimer;
        private int LoopAreaX;
        private int LoopAreaY;
        private string SelectUnitMeasure;
        private double Range;
        private double Resolution;
        private double Display_Measure;
        public event Action OnRunClicked;
        public event Action OnCancelClicked;
        public event Action <double> OnMeasurement;
        public event Action<double> OnMeasurementWithDisplay;
        private CancellationTokenSource Scan_cts; // CancellationTokenSource for scan operation
        private readonly SemaphoreSlim SerialLock = new SemaphoreSlim(1, 1); // Semaphore to control access to the serial port
        private CancellationTokenSource MonitorToken; // CancellationTokenSource for monitoring task
        private Task MonitorTask;
        public int PositionX { get; private set; }
        public int PositionY { get; private set; }
        public string MessageState { get; private set; }


        public AxisControl(Ivi.Visa.Interop.FormattedIO488 myMMC, SerialPort mySerialPort, Ivi.Visa.Interop.FormattedIO488 myDMM)
        {
            InitializeComponent();
            //send value interface from frmMain01
            this.myMMC = myMMC;
            this.mySerialPort = mySerialPort;
            this.myDMM = myDMM;
           
            //Setup Value
            CblStepMotor.Items.AddRange(new string[] { "100", "200", "300", "400", "500", "1000" });
            unitXComboBox.Items.AddRange(new string[] { "cm", "mm", "μm" });
            unitYComboBox.Items.AddRange(new string[] { "cm", "mm", "μm" });
            delaySteppingComboBox.Items.AddRange(new string[] {"1000", "2000", "3000", "100", "200" });
            CBtrigger.Items.AddRange(new string[] {"IMMediate", "BUS"});

            RB_resolution4digits.Text = "4\u00BD digits";

            
        }

        #region Vexta Position Monitor
        public void StartPositionMonitor(bool StatusPort)
        {
            if (this.IsDisposed || !this.IsHandleCreated)
                return;

            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() =>
                    StartPositionMonitor(StatusPort)));
                return;
            }

            if (StatusPort)
            {
                // ป้องกันการเปิด Monitor ซ้ำ
                if (MonitorTask != null && !MonitorTask.IsCompleted)
                    return;

                MonitorToken?.Dispose();

                MonitorToken = new CancellationTokenSource();

                CancellationToken token = MonitorToken.Token;

                MonitorTask = Task.Run(
                    () => Monitoring_Position(token));
            }
            else
            {
                // ยกเลิก Background Monitor
                MonitorToken?.Cancel();
            }
        }

        public async Task StopPositionMonitor(bool StatusPort)
        {
            if (!StatusPort)
            {
                if (MonitorToken == null)
                    return;

                MonitorToken.Cancel();

                if (MonitorTask != null)
                {
                    await MonitorTask;
                }

                MonitorToken.Dispose();
                MonitorToken = null;
                MonitorTask = null;
            }

        }

        private async Task Monitoring_Position(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    bool StatusRead = await ReadPositionStatus_Vexta();

                    if (StatusRead)
                    {
                        Debug.WriteLine($"X: {PositionX}, Y: {PositionY}");
                        Report_positon.Invoke((MethodInvoker)(() => Report_positon.Text = $"X: {PositionX}, Y: {PositionY}"));
                    }

                    await Task.Delay(500, token); // Delay for 500ms before the next read
                }
                catch (OperationCanceledException) // Handle cancellation
                {
                    break;
                }
            }

        }
        //เมทอดอ่านสถานะปัจจุบันของมอเตอร์ Vexta
        private async Task<bool> ReadPositionStatus_Vexta()
        {
            await SerialLock.WaitAsync();

            try
            {
                if (!mySerialPort.IsOpen)
                {
                    return false;
                }

                mySerialPort.WriteLine("Q:");
                string response = mySerialPort.ReadLine();
                mySerialPort.ReadTimeout = 500; // Set a timeout for reading the response
                MessageState = response;
                string[] parts = response.Split(',');

                if (parts.Length >= 2 &&
                   int.TryParse(parts[0].Trim(), out int state_x) &&
                   int.TryParse(parts[1].Trim(), out int state_y))
                {
                    PositionX = state_x;
                    PositionY = state_y;
                }
                return true;

            }
            catch (TimeoutException ex)
            {
                ShowMessage("ERROR", "Timeout Exception: " + ex.Message);
                return false;
            }
            finally
            {
                SerialLock.Release(); //คำส่ังนี้จะถูกเรียกใช้เพื่อปล่อยล็อกของ SemaphoreSlim หลังจากการอ่านเสร็จสิ้น ไม่ว่าจะสำเร็จหรือเกิดข้อผิดพลาด
            }
        }

        #endregion

        //เมทอดควบคุมการแสดงผลของ UI เมื่อกดเข้าโหมดเครื่องมือวัด
        private void UIControlDisabled(bool EnabledItem)
        {
         
            RB_resolution4digits.Enabled = !EnabledItem;
            RB_resolutionMIN.Enabled = !EnabledItem;
            RB_resolutionCustom.Enabled = !EnabledItem;
            RB_resolutionAuto.Enabled = !EnabledItem;
            RB_autorange.Enabled = !EnabledItem;
            RB_Customrange.Enabled = !EnabledItem;
            Btn_QueryResolution.Enabled = !EnabledItem;
            CBtrigger.Enabled = !EnabledItem;
            totalAreaXTextBox.Enabled = !EnabledItem;
            totalAreaYTextBox.Enabled = !EnabledItem;
            moveStepXTextBox.Enabled = !EnabledItem;
            moveStepYTextBox.Enabled = !EnabledItem;
            delaySteppingComboBox.Enabled = !EnabledItem;
            unitXComboBox.Enabled = !EnabledItem;
            unitYComboBox.Enabled = !EnabledItem;
            RB_gpib.Enabled = !EnabledItem;
            RB_rs232.Enabled = !EnabledItem;
            Btn_ResetHome.Enabled = !EnabledItem;
            Btn_YDown.Enabled = !EnabledItem;
            Btn_YUp.Enabled = !EnabledItem;
            Btn_XLeft.Enabled = !EnabledItem;
            Btn_XRight.Enabled = !EnabledItem;
            Btn_stopmotor.Enabled = !EnabledItem;
            CblStepMotor.Enabled = !EnabledItem;
            RBcurrent.Enabled = !EnabledItem;
            RBvoltage.Enabled = !EnabledItem;
            RBfrequency.Enabled = !EnabledItem;
            RBsource_AC.Enabled = !EnabledItem;
            RBsource_DC.Enabled = !EnabledItem;



        }

        //เมทอดควบคุมการแสดงผลของ UI เมื่อเลือกโหมดการวัดความถี่
        private void UIVisbleControl(bool VisibleItem)
        {
            GBSource.Visible = !VisibleItem;
            //STriggerlabel.Visible = !VisibleItem;
            //CBtrigger.Visible = !VisibleItem;
        }

        private void AxisControl_Load(object sender, EventArgs e)
        {
            InputValue_area.DataSource = new CalculateArea_Bind(); //Bind DataSource to the CalculateArea_Bind class
            UIButtonPortEnabled(); //Check the selected port and enable/disable the corresponding UI elements
            UIControlDisabled(true); //Disable all controls initially

            InitializeDefaultSettings();

            CBrange.Enabled = false;
            Numeric_Range.Enabled = false;
            Numeric_Resolution.Enabled = false;
            CBtrigger.SelectedItem = GlobalMeasurementSettings.Instance.TriggerMode; //ค่าเริ่มต้น
            GBreport_Axis.Visible = false;
            GBreport_Data.Visible = false;
            Report_positon.ForeColor = Color.BlueViolet;
            Report_positon.Text = "Testing Position MMC2";
            Range_Control_Measurement();

            GlobalMeasurementSettings.Instance.SettingsChanged += Instance_SettingsChanged;

        }

        #region Events for Scan Grid Initialization and Status Changes
        public event Action<int, int> ScanGridInitializeRequested;
        public event Action<int, int, ScanCellStatus> ScanStatusChanged;   // row, column, status
        #endregion

        #region Setup Default Value Settings
        private void InitializeDefaultSettings()
        {
            var settings = GlobalMeasurementSettings.Instance;

            // ==========================================
            // 1. Type Measurement
            // ==========================================

            settings.MeasureMode = MeasureMode.Voltage;
            RBvoltage.Checked = true;


            // ==========================================
            // 2. Type Source
            // ==========================================

            settings.SourceMode = SourceMode.DC;
            RBsource_DC.Checked = true;


            // ==========================================
            // 3. Range
            // ==========================================

            settings.RangeControl = RangeMode.AUTO;
            RB_autorange.Checked = true;

            Numeric_Range.Enabled = false;
            CBrange.Enabled = false;


            // ==========================================
            // 4. Resolution
            // ==========================================

            settings.ResolutionControl = ResolutionMode.AUTO;
            RB_resolutionAuto.Checked = true;

            // ==========================================
            // 5. Source Trigger
            // ==========================================

            settings.TriggerMode = TriggerMode.BUS;
            CBtrigger.SelectedItem = "BUS";


            // ==========================================
            // 6. Total Scanning Area
            // ==========================================

            totalAreaXTextBox.Text = "25";
            totalAreaYTextBox.Text = "25";


            // ==========================================
            // 7. Resolution Scanning Area
            // ==========================================

            moveStepXTextBox.Text = "1";
            moveStepYTextBox.Text = "1";

            // Step Unit
            if (!unitXComboBox.Items.Contains("mm"))
                unitXComboBox.Items.Add("mm");

            if (!unitYComboBox.Items.Contains("mm"))
                unitYComboBox.Items.Add("mm");

            unitXComboBox.SelectedItem = "mm";
            unitYComboBox.SelectedItem = "mm";


            // ==========================================
            // 8. Delay Step
            // ==========================================

            const string defaultDelay = "1000";

            if (!delaySteppingComboBox.Items.Contains(defaultDelay))
                delaySteppingComboBox.Items.Add(defaultDelay);

            delaySteppingComboBox.SelectedItem = defaultDelay;


            // ==========================================
            // 9. Update UI
            // ==========================================

            UIVisbleControl(false); //ซ่อน UI ที่ไม่จำเป็นสำหรับโหมดการวัดความถี่

            Range_Control_Measurement();
        }

        #endregion

        #region Event Handlers for GlobalMeasurementSettings Changes
        private void Instance_SettingsChanged(object sender, EventArgs e)
        {
            UpdateControlUIreport();
        }

        //เมทอดควบคุมการแสดงผลของ UI เมื่อเลือกประเภทมอเตอร์
        private void UpdateControlUIreport()
        {
            if (GlobalMeasurementSettings.Instance.SelectedModel == "Chuoseiki")
            {
                GBreport_Data.Visible = true;
                GBreport_Axis.Visible = false;
                GBreport_Data.Size = new Size(302, 236);
                RB_rs232.Visible = true;
                RB_gpib.Visible = true;
                

                RB_gpib.Checked = true; //Set GPIB as default for Chuoseiki
                UIControlDisabled(false); //Enable all controls when Chuoseiki is selected
                UIButtonPortEnabled(); //Check the selected port and enable/disable the corresponding UI elements
            }
            else if (GlobalMeasurementSettings.Instance.SelectedModel == "Vexta")
            {
                GBreport_Data.Visible = true;
                GBreport_Axis.Visible = true;
                GBreport_Data.Size = new Size(302, 106);
                RB_gpib.Visible = false;
                RB_rs232.Visible =true;
              

                RB_rs232.Checked = true; //Set RS232 as default for Vexta
                UIControlDisabled(false); //Enable all controls when Vexta is selected
                UIButtonPortEnabled(); //Check the selected port and enable/disable the corresponding UI elements
            }
            else
            {
                GBreport_Axis.Visible = false;
            }
        }

        private void RB_rs232_CheckedChanged(object sender, EventArgs e)
        {
            UIButtonPortEnabled(); //Check the selected port and enable/disable the corresponding UI elements
        }

        private void RB_gpib_CheckedChanged(object sender, EventArgs e)
        {
            UIButtonPortEnabled(); //Check the selected port and enable/disable the corresponding UI elements   
        }

        private string ValueStepping()
        {
            if (CblStepMotor.SelectedItem != null)
            {
                StepMotor_Selected = CblStepMotor.SelectedItem.ToString();
                return StepMotor_Selected;
            }
            else
            {
                return "null";
            }
            
        }
        private void CBtrigger_SelectedIndexChanged(object sender, EventArgs e)
        {
            string selected = CBtrigger.SelectedItem?.ToString();

            switch (selected)
            {
                case "IMMediate":
                    GlobalMeasurementSettings.Instance.TriggerMode = TriggerMode.IMMediate;
                    Debug.WriteLine("Trigger Select = " + GlobalMeasurementSettings.Instance.TriggerMode);
                    break;
                case "BUS":
                    GlobalMeasurementSettings.Instance.TriggerMode = TriggerMode.BUS;
                    Debug.WriteLine("Trigger Select = " + GlobalMeasurementSettings.Instance.TriggerMode);
                    break;
                //case "EXTernal": // kept for reference if needed in future
                //    GlobalMeasurementSettings.Instance.TriggerMode = TriggerMode.EXTernal;
                //    Debug.WriteLine("Trigger Select = " + GlobalMeasurementSettings.Instance.TriggerMode);
                //    break;
                default:
                    CBtrigger.SelectedIndex = -1;
                    GlobalMeasurementSettings.Instance.TriggerMode = TriggerMode.None;
                    Debug.WriteLine("Not Found Trigger Measurement: " + selected);
                    break;
            }


        }
        private void RBfrep_CheckedChanged(object sender, EventArgs e)
        {
            UIVisbleControl(true);

            GlobalMeasurementSettings.Instance.MeasureMode = MeasureMode.Frequency;
            GlobalMeasurementSettings.Instance.SourceMode = SourceMode.None;
        }

        private void RBvoltage_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
            UIVisbleControl(false);

            GlobalMeasurementSettings.Instance.MeasureMode = MeasureMode.Voltage;
        }
        private void RBcurrent_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
            UIVisbleControl(false);
    
            GlobalMeasurementSettings.Instance.MeasureMode = MeasureMode.Current;
        }
        private void RBsource_DC_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
            GlobalMeasurementSettings.Instance.SourceMode = SourceMode.DC;
        }
        private void RBsource_AC_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
            GlobalMeasurementSettings.Instance.SourceMode = SourceMode.AC;
        }
        private void RB_autoOFF_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.AutozeroMode = "OFF";
        }
        private void RB_autoON_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.AutozeroMode = "ON";
        }
        private void RB_autoOnce_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.AutozeroMode = "ONCE";
        }
        private void RB_autorange_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
        }
        private void RB_Customrange_CheckedChanged(object sender, EventArgs e)
        {
            Range_Control_Measurement();
        }
        private void RB_resolution4digits_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.ResolutionControl = ResolutionMode.DIGITS_4;
            Numeric_Resolution.Enabled = false; 
        }
        private void RB_resolutionMIN_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.ResolutionControl = ResolutionMode.MIN;
            Numeric_Resolution.Enabled = false;
        }
        private void RB_resolutionMAX_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.ResolutionControl = ResolutionMode.MAX;
            Numeric_Resolution.Enabled = false;
        }
        private void RB_resolutionAuto_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.ResolutionControl = ResolutionMode.AUTO;
            Numeric_Resolution.Enabled = false;
        }
        private void RB_resolutionCustom_CheckedChanged(object sender, EventArgs e)
        {
            GlobalMeasurementSettings.Instance.ResolutionControl = ResolutionMode.CUSTOM;
            Numeric_Resolution.Enabled = true;
            Numeric_Resolution.Value = (decimal)GetDefaultResolution();
        }

        #endregion

        #region Resolution_Measurement

        //สร้างแมปคำสั่ง SCPI สำหรับโหมดการวัด
        private Dictionary<(MeasureMode,SourceMode), string> Measurement_SCPI_Command()
        {
           var Measurement_Mode = new Dictionary<(MeasureMode, SourceMode), string>
           {
                { (MeasureMode.Voltage, SourceMode.DC), "VOLT:DC" },
                { (MeasureMode.Voltage, SourceMode.AC), "VOLT:AC" },
                { (MeasureMode.Current, SourceMode.DC), "CURR:DC" },
                { (MeasureMode.Current, SourceMode.AC), "CURR:AC" },
                { (MeasureMode.Frequency, SourceMode.None), "FREQ" },
                //{ (MeasureMode.Period, SourceMode.None), "PER" }, //no used
                //{ (MeasureMode.Resistance2Wire, SourceMode.None), "RES" },
                //{ (MeasureMode.Resistance4Wire, SourceMode.None), "FRES" }
           };

           return Measurement_Mode;

        }


        private double GetDefaultRange()
        {
            if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Voltage)
            {
                switch (GlobalMeasurementSettings.Instance.SourceMode)
                {
                    case SourceMode.DC:
                        return 10.0; // 10V
                    case SourceMode.AC:
                        return 10.0; // 10V
                    default:
                        return 1.0; // fallback
                }
            }
            else if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Current)
            {
                switch (GlobalMeasurementSettings.Instance.SourceMode)
                {
                    case SourceMode.DC:
                        return 0.1; // 100mA
                    case SourceMode.AC:
                        return 0.1; // 100mA
                    default:
                        return 1.0; // fallback
                }
            }
            else
            {
                return 1.0; // fallback
            }
        }

        private double GetDefaultResolution()
        {
            if(GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Voltage)
    {
                switch(GlobalMeasurementSettings.Instance.SourceMode) 
                { 
                    case SourceMode.DC:
                        return 0.0001; // 100uV
                    case SourceMode.AC:
                        return 0.0001; // 100uV
                    default:
                        return 0.001; // fallback
                }
            }
            else if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Current)
            {
                switch(GlobalMeasurementSettings.Instance.SourceMode)
                {
                    case SourceMode.DC:
                        return 0.0001; // 100uA
                    case SourceMode.AC:
                        return 0.0001; // 100uA
                    default:
                        return 0.001; // fallback
                }
            }
            else
            {
                return 0.001; // fallback
            }
           
        }


        #endregion

        #region Reange_Measurement

        //ตั้งค่าขอบเขตการวัด บน UI
        private void Range_Control_Measurement()
        {
            if (RB_autorange.Checked)
            {
                CBrange.Enabled = false;
                Numeric_Range.Enabled = false;
                GlobalMeasurementSettings.Instance.RangeControl = RangeMode.AUTO;
          
            }
            else if (RB_Customrange.Checked)
            {
                CBrange.Enabled = true;
                Numeric_Range.Enabled = true;
                GlobalMeasurementSettings.Instance.RangeControl = RangeMode.CUSTOM;
                RangeUnitMeasurement();
            }

        }

        //ตั้งค่าหน่วยขอบเขตการวัด บน ComboBox UI
        private void RangeUnitMeasurement()
        {
            if (RBvoltage.Checked)
            {
                SelectUnitMeasure = "V";
                Numeric_Range.Value = (decimal)GetDefaultRange();
                CBrange.Items.Clear();
                CBrange.Items.AddRange(new string[] { "V", "mV" });
                CBrange.SelectedItem = SelectUnitMeasure; // Set default selection
                
            }
            else if (RBcurrent.Checked)
            {
                SelectUnitMeasure = "mA";
                Numeric_Range.Value = (decimal)GetDefaultRange();
                CBrange.Items.Clear();
                CBrange.Items.AddRange(new string[] { "A", "mA", "nA" });
                CBrange.SelectedItem = SelectUnitMeasure; // Set default selection
                
            }
        }


        #endregion

        #region SCPI CONFigure Measurement Settings
        //สร้างคำสั่ง SCPI สำหรับการตั้งค่าการวัดล่วงหน้า CONFigure
        private string Build_ConfigCommand()
        {
            try
            {
                string formattedRange = string.Empty;
                string formattedResolution = string.Empty;
                // สร้างแมปคำสั่ง SCPI สำหรับโหมดการวัด
                var map = Measurement_SCPI_Command();
                var key = (GlobalMeasurementSettings.Instance.MeasureMode, GlobalMeasurementSettings.Instance.SourceMode);

                // ตรวจสอบว่ามีคำสั่ง SCPI สำหรับโหมดการวัดที่เลือกหรือไม่
                if (!map.TryGetValue(key, out string baseCommand))
                {
                    throw new InvalidOperationException("ไม่พบโหมดการวัด");
                }
                else
                {

                    // ตั้งค่าขอบเขตการวัด
                    switch (GlobalMeasurementSettings.Instance.RangeControl)
                    {
                        case RangeMode.AUTO:
                            formattedRange = "DEF";
                            break;

                        case RangeMode.CUSTOM:
                            double rangeValue = (double)Numeric_Range.Value;
                            string SelectUnit = CBrange.SelectedItem.ToString();
                            Range = ConvertValueOnUnit(rangeValue, SelectUnit);
                            formattedRange = FormatRange(Range);
                            break;

                        default:
                            throw new InvalidOperationException("Range Mode ไม่ถูกต้อง");
                    }

                    // ตั้งค่าความละเอียดการวัด
                    switch (GlobalMeasurementSettings.Instance.ResolutionControl)
                    {
                        case ResolutionMode.AUTO:
                            formattedResolution = "DEF";
                            break;

                        case ResolutionMode.MIN:
                            formattedResolution = "MIN";
                            break;

                        case ResolutionMode.MAX:
                            formattedResolution = "MAX";
                            break;

                        case ResolutionMode.DIGITS_4:
                            Resolution = 0.0001;
                            formattedResolution = FormatResolution(Resolution);
                            break;

                        case ResolutionMode.CUSTOM:
                            Resolution = (double)Numeric_Resolution.Value;
                            formattedResolution = FormatResolution(Resolution);
                            break;

                        default:
                            throw new InvalidOperationException("Resolution Mode ไม่ถูกต้อง");
                    }



                }

                // สร้างคำสั่ง SCPI
                string command = $"CONF:{baseCommand} {formattedRange}, {formattedResolution}";

                Debug.WriteLine(command);
                return command;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error in Build_ConfigCommand: " + ex.Message);
                return string.Empty;

            }
        }

        #endregion

        #region SCPI Measure Command Settings
        private string Build_MeasureCommand()
        {
            try
            {
                string formattedRange = string.Empty;
                string formattedResolution = string.Empty;

                // สร้างแมปคำสั่ง SCPI สำหรับโหมดการวัด
                var map = Measurement_SCPI_Command();
                var key = (GlobalMeasurementSettings.Instance.MeasureMode, GlobalMeasurementSettings.Instance.SourceMode);

                // ตรวจสอบว่ามีคำสั่ง SCPI สำหรับโหมดการวัดที่เลือกหรือไม่
                if (!map.TryGetValue(key, out string baseCommand))
                {
                    throw new InvalidOperationException("ไม่พบโหมดการวัด");
                }
                else
                {
                    // ตั้งค่าขอบเขตการวัด
                    switch (GlobalMeasurementSettings.Instance.RangeControl)
                    {
                        case RangeMode.AUTO:
                            formattedRange = "DEF";
                            break;

                        case RangeMode.CUSTOM:
                            double rangeValue = (double)Numeric_Range.Value;
                            string SelectUnit = CBrange.SelectedItem.ToString();
                            Range = ConvertValueOnUnit(rangeValue, SelectUnit);
                            formattedRange = FormatRange(Range);
                            break;

                        default:
                            throw new InvalidOperationException("Range Mode ไม่ถูกต้อง");
                    }

                    // ตั้งค่าความละเอียดการวัด
                    switch (GlobalMeasurementSettings.Instance.ResolutionControl)
                    {
                        case ResolutionMode.AUTO:
                            formattedResolution = "DEF";
                            break;

                        case ResolutionMode.MIN:
                            formattedResolution = "MIN";
                            break;

                        case ResolutionMode.MAX:
                            formattedResolution = "MAX";
                            break;

                        case ResolutionMode.DIGITS_4:
                            Resolution = 0.0001;
                            formattedResolution = FormatResolution(Resolution);
                            break;

                        case ResolutionMode.CUSTOM:
                            Resolution = (double)Numeric_Resolution.Value;
                            formattedResolution = FormatResolution(Resolution);
                            break;

                        default:
                            throw new InvalidOperationException("Resolution Mode ไม่ถูกต้อง");
                    }

                }

                // สร้างคำสั่ง SCPI
                string command = $"MEAS:{baseCommand}? {formattedRange}, {formattedResolution}";

                Debug.WriteLine(command);
                return command;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error in Build_ConfigCommand: " + ex.Message);
                return string.Empty;

            }
        }

        private string FormatResolution(double resolution)
        {
            if (Math.Abs(resolution) < 0.001)
                return resolution.ToString("0.###E-0");
            else
                return resolution.ToString("G6"); // รองรับทั้งทศนิยมและ exponential
        }

        private string FormatRange(double range)
        {
            if (Math.Abs(range) < 0.001)
                return range.ToString("0.###E-0");
            else
                return range.ToString("G6");
        }


        //แปลงค่าขอบเขตการวัดเป็นหน่วยมาตรฐาน
        private double ConvertValueOnUnit(double Value, string Unit)
        {
            switch (Unit)
            {
                case "mV":
                    return Value * 1E-3;
                case "V":
                    return Value;
                case "A":
                    return Value;
                case "mA":
                    return Value * 1E-3;
                case "nA":
                    return Value * 1E-9;
                default:
                    throw new Exception("Unknown Unit");
            }
        }

        #endregion

        #region DMM Setup Measurement Command
        private void SetupMeasurementCommand()
        {
            if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Voltage || GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Current)
            {
                if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.BUS)
                {
                    myDMM.WriteString(Build_ConfigCommand()); //ตั้งค่าการวัดล่วงหน้า
                    myDMM.WriteString("TRIGger:SOURce BUS"); //ตั้งค่าแหล่งทริกเกอร์เป็น BUS
                    myDMM.WriteString("SAMPle:COUNt 1"); //ตั้งค่าจำนวนการวัด
                    myDMM.WriteString("TRIGger:COUNt 1"); //ตั้งค่าจำนวนทริกเกอร์

                }
                else if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.IMMediate)
                {
                    myDMM.WriteString(Build_MeasureCommand());

                }
            }
            else if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Frequency)
            {
                if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.IMMediate)
                {
                    myDMM.WriteString(Build_MeasureCommand());

                }
                else if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.BUS)
                {
                    myDMM.WriteString(Build_ConfigCommand()); //ตั้งค่าการวัดล่วงหน้า
                    myDMM.WriteString("TRIGger:SOURce BUS"); //ตั้งค่าแหล่งทริกเกอร์เป็น BUS
                    myDMM.WriteString("SAMPle:COUNt 1"); //ตั้งค่าจำนวนการวัด
                    myDMM.WriteString("TRIGger:COUNt 1"); //ตั้งค่าจำนวนทริกเกอร์

                }
            }           

        }

        private async Task Measure_Trigger(CancellationToken token)
        {
            await Task.Run(() =>
            {
                if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.BUS)
                {
                    myDMM.WriteString("INIT");
                    myDMM.WriteString("*TRG"); //if Select Trigger_Source == BUS will accept command IEEE-488
                    myDMM.WriteString("FETC?");

                }
                else if (GlobalMeasurementSettings.Instance.TriggerMode == TriggerMode.IMMediate)
                {
                    //None command
                }

            }, token);
        }

        //-----------------------------------------------Data Acquisition Measurement---------------------------------------------

        private void SendDataMeasurement(double MeasurementValue, double DisplayValue)
        {
            OnMeasurement?.Invoke(MeasurementValue);
            OnMeasurementWithDisplay?.Invoke(DisplayValue);
        }

        // Store the simulated state at the class level so it drifts realistically
        private static readonly Random _random = new Random();
        private static readonly object _randomLock = new object();

        private double _simulatedVoltage = 220.0;
        private readonly bool _isSimulationMode = true; // Toggle between real DMM and simulator

        // Helper method because Math.Clamp does not exist in .NET Framework 4.8
        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private async Task<string> ReadMeasurementasync(CancellationToken token)
        {
            try
            {
                return await Task.Run(() =>
                {
                    //string Value_Masurement = myDMM.ReadString().Trim();
                    //string Value_Masurement = "-1.38778E-04"; //Test Code

                    //ramdom value for simulation
                    if (_isSimulationMode)
                    {
                        lock (_randomLock)
                        {
                            // Simulate a small random drift in the voltage
                            double drift = (_random.NextDouble() - 0.5) * 0.1; // Drift between -0.05 and +0.05
                            _simulatedVoltage += drift;
                            // Clamp the simulated voltage to a reasonable range (e.g., 210V to 230V)
                            _simulatedVoltage = Clamp(_simulatedVoltage, 210.0, 230.0);
                        }
                    }


                    return _simulatedVoltage.ToString("0.00000E+00");


                }, token);
            }
            catch (Exception ex)
            {
                ShowMessage("ERROR", "Failed to read measurement result: " + ex.Message);
            }

            return null;
            
        }

        private void UpdateMeasurementUI(string Result_DMM)
        {
            try
            {
                //แปลงค่าวัดเป็น double
                double Result_Measures = double.Parse(Result_DMM);
                //แสดงผลบน UI
                Reportdata.AppendText($"Raw Data: {Result_DMM}" + Environment.NewLine);
                Debug.WriteLine($"MeasurementResult: {Result_Measures} ");
                //แปลงค่าวัดตามหน่วยที่เลือกแสดงผล
                Display_Measure = ConvertValueOnUnitDisplay(Result_DMM);
                SendDataMeasurement(Result_Measures, Display_Measure);
            }
            catch (Exception ex)
            {
                ShowMessage("ERROR", "Failed to read measurement result: " + ex.Message);
                Debug.WriteLine("Error reading measurement: " + ex.Message);
                double Result_Measures = double.NaN;
                SendDataMeasurement(Result_Measures, Result_Measures);
            }
        }

        #endregion

        #region Display Unit Conversion
        private double ConvertValueOnUnitDisplay(string measurement)
        {
            string Exponent = measurement.Substring(measurement.IndexOf("E")); //ดึงค่าเลขยกกำลังออก
            double Value = double.Parse(measurement); //ค่าจริงก่อนแปลงหน่วย
            string UnitMeasure = "";
            double Measurement_Value;
            string SI_Prefix;


            // กำหนดหน่วยการวัดตามโหมดการวัด
            if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Voltage)
            {
                UnitMeasure = "V";
            }
            else if (GlobalMeasurementSettings.Instance.MeasureMode == MeasureMode.Current)
            {
                UnitMeasure = "A";
            }

           
            switch (Exponent)
            {
                case "E-12":
                    SI_Prefix = "p"; //pico official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E-11":
                    SI_Prefix = "n"; //nano
                    Measurement_Value = Value * 1E9;
                    break;
                case "E-10":
                    SI_Prefix = "n"; //nano
                    Measurement_Value = Value * 1E9;
                    break;
                case "E-09":
                    SI_Prefix = "n"; //nano official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E-08":
                    SI_Prefix = "μ"; //micro
                    Measurement_Value = Value * 1E6;
                    break;
                case "E-07":
                    SI_Prefix = "μ"; //micro
                    Measurement_Value = Value * 1E6;
                    break;
                case "E-06":
                    SI_Prefix = "μ"; //micro official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E-05":
                    SI_Prefix = "m"; //milli
                    Measurement_Value = Value * 1E3;
                    break;
                case "E-04":
                    SI_Prefix = "m"; //milli
                    Measurement_Value = Value * 1E3;
                    break;
                case "E-03":
                    SI_Prefix = "m"; //milli official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E-02":
                    SI_Prefix = "m"; //milli
                    Measurement_Value = Value * 1E3;
                    break;
                case "E-01":
                    SI_Prefix = "m"; //milli
                    Measurement_Value = Value * 1E3;
                    break;
                case "E+01":
                    SI_Prefix = "K"; //kilo
                    Measurement_Value = Value * 1E-3;
                    break;
                case "E+02":
                    SI_Prefix = "K"; //kilo
                    Measurement_Value = Value * 1E-3;
                    break;
                case "E+03":
                    SI_Prefix = "K"; //kilo official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E+04":
                    SI_Prefix = "K"; //kilo
                    Measurement_Value = Value * 1E-3;
                    break;
                case "E+05":
                    SI_Prefix = "K"; //kilo
                    Measurement_Value = Value * 1E-3;
                    break;
                case "E+06":
                    SI_Prefix = "M"; //Mega official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E+07":
                    SI_Prefix = "M"; //Mega
                    Measurement_Value = Value * 1E-6;
                    break;
                case "E+08":
                    SI_Prefix = "M"; //Mega
                    Measurement_Value = Value * 1E-6;
                    break;
                case "E+09":
                    SI_Prefix = "G"; //Giga official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                case "E+10":
                    SI_Prefix = "G"; //Giga
                    Measurement_Value = Value * 1E-9;
                    break;
                case "E+11":
                    SI_Prefix = "G"; //Giga
                    Measurement_Value = Value * 1E-9;
                    break;
                case "E+12":
                    SI_Prefix = "T"; //Tera official
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
                default:
                    SI_Prefix = "";
                    Measurement_Value = double.Parse(measurement.Substring(0, measurement.IndexOf("E")));
                    break;
            }

            // แสดงผลลัพธ์พร้อมหน่วยการวัด
            GlobalMeasurementSettings.Instance.UnitPrefix = $"{SI_Prefix}{UnitMeasure}";
            Debug.WriteLine($"[Display Measurement:] {Measurement_Value} {GlobalMeasurementSettings.Instance.UnitPrefix}");
            return Measurement_Value; //ค่าที่แปลงหน่วยแล้ว
        }


        //--------------------------------------------------Validator Error Provider------------------------------------------------

        #endregion

        #region Validator Error Provider
        private void ShowValidatorError(Control parent, EntityValidator entityclass)
        {
            if (parent is null)
            {
                throw new ArgumentNullException(nameof(parent));
            }

            foreach (Control control in this.Controls)
            {
                string propName = control.DataBindings["Text"]?.BindingMemberInfo.BindingField;
                if (!string.IsNullOrEmpty(propName))
                {
                    string error = entityclass[propName]; // Trigger IDataErrorInfo
                    errorProvider1.SetError(control, error);
                }

            }
        }

        //เมทอดตรวจสอบความถูกต้องของข้อมูลการสแกนพื้นที่ จากคลาส CalculateArea_Bind ที่ป้อนบนฟอร์ม
        public bool IsValidScaningArea(out ScanSettings settings)
        {
            settings = null;

            // Requitment Class
            CalculateArea_Bind calculate = InputValue_area.Current as CalculateArea_Bind;
            calculate.EnableValidation = true;
            InputValue_area.EndEdit();
            //ErrorProvider
            ShowValidatorError(this, calculate);
           


            if (calculate != null)
            {
                if (calculate.IsValid)
                {
                    //เก็บตัวแปรเรียกใช้ต่อในคลาสย่อย แล้วคืนค่าตามเงื่อนไข
                    ValueProcessX = MovementPositiveX(calculate.MoveStepX, calculate.UnitX);
                    ValueProcessY = MovementPositiveY(calculate.MoveStepY, calculate.UnitY);
                    ValueNegativeX = MovementNegativeX(calculate.MoveStepX, calculate.UnitX);
                    ValueTimer = calculate.ReturnTimer();
                    LoopAreaX = calculate.CalAreaScanningX();
                    LoopAreaY = calculate.CalAreaScanningY();

                    GlobalMeasurementSettings.Instance.CountOfRows = LoopAreaY;
                    GlobalMeasurementSettings.Instance.CountOfColumns = LoopAreaX;

                    settings = new ScanSettings
                    {
                        AreaX = calculate.CalAreaScanningX(),
                        AreaY = calculate.CalAreaScanningY(),
                        StepX = calculate.CalculateStepX(),
                        StepY = calculate.CalculateStepY(),
                        StartX = 0,
                        StartY = 0
                    };

                    return true;

                }

                ValidationContext context = new ValidationContext(calculate, null, null);
                IList<ValidationResult> errors = new List<ValidationResult>();
                string results = "";
                if (!Validator.TryValidateObject(calculate, context, errors, true))
                {
                    foreach (ValidationResult result in errors)
                    {
                        results = results + result.ErrorMessage + Environment.NewLine;

                    }
                    //MessageBox.Show(results, "Message", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    ShowMessage("ERROR", $"{results}");
                    return false;
                }
            }

            return false;
        }
        //private bool ValidGlobalMeasurementSettings()
        //{
        //    if (string.IsNullOrEmpty(GlobalMeasurementSettings.Instance.MeasureMode) ||
        //        string.IsNullOrEmpty(GlobalMeasurementSettings.Instance.SourceMode) ||
        //        string.IsNullOrEmpty(GlobalMeasurementSettings.Instance.RangeControl) ||
        //        string.IsNullOrEmpty(GlobalMeasurementSettings.Instance.ResolutionControl) ||
        //        string.IsNullOrEmpty(GlobalMeasurementSettings.Instance.TriggerMode))
        //    {
        //        ShowMessage("ERROR", "กรุณาตั้งค่าการวัดให้ครบถ้วน");
        //        return false;
        //    }
        //    return true;
        //}

        #endregion

        public void ShowMessage(string type, string message)
        {
            Form MessageNotify = new MessageBox_Notify(type, message);
            MessageNotify.ShowDialog();
        }

        private void MMC_Write(string command)
        {
            try
            {
                if (RB_gpib.Checked)
                {
                    myMMC.WriteString(command);
                    myMMC.WriteString("G:");
                    Debug.WriteLine("Status== GPIB");
                }
                else if (RB_rs232.Checked)
                {
                    mySerialPort.WriteLine(command);
                    mySerialPort.WriteLine("G:");
                    Debug.WriteLine("Status== Rs232");
                }
         
            }
            catch (Exception Ex){
                ShowMessage("ERROR", "Can't Drive SteppingMotor\n " + Ex.Message);
            }
        }

        //เมธอดตรวจสอบเมื่อกด radio button ของพอร์ตการเชื่อมต่อ GPIB หรือ RS232 เพื่อเปิด/ปิดปุ่มควบคุมการขับมอเตอร์
        private void UIButtonPortEnabled()
        {
            //ตรวจสอบว่าประเภทของมอเตอร์ที่เลือกเป็น Chuoseiki หรือ Vexta และเปิด/ปิดปุ่มควบคุมตามประเภทการเชื่อมต่อ
            if (GlobalMeasurementSettings.Instance.SelectedModel == "Chuoseiki")
            { 
                //เปิด/ปิดปุ่มควบคุมตามประเภทการเชื่อมต่อ
                if (RB_rs232.Checked)
                {
                    Btn_YUp.BackColor = Color.Red;
                    Btn_YDown.BackColor = Color.Red;
                    Btn_YUp.Enabled = false;
                    Btn_YDown.Enabled = false;


                }
                else if (RB_gpib.Checked)
                {
                    Btn_YUp.BackColor = Color.White;
                    Btn_YDown.BackColor = Color.White;
                    Btn_YUp.Enabled = true;
                    Btn_YDown.Enabled = true;
                    Btn_runscaning.Enabled = true;

                }
            }
            else if (GlobalMeasurementSettings.Instance.SelectedModel == "Vexta")
            {
                if (RB_rs232.Checked)
                {
                    Btn_YUp.BackColor = Color.White;
                    Btn_YDown.BackColor = Color.White;
                    Btn_YUp.Enabled = true;
                    Btn_YDown.Enabled = true;
                    Btn_runscaning.Enabled = true;
                }
            }
            else
            {
                Btn_runscaning.Enabled = false;
                BtnCancel_scaning.Enabled = false;
            }
        }

        #region Button Control movement
        private void Btn_ResetHome_Click(object sender, EventArgs e)
        {
            try
            {
                if(GlobalMeasurementSettings.Instance.SelectedModel == "Chuoseiki")
                {
                    if (RB_gpib.Checked)
                    {
                        myMMC.WriteString("H:W");
                    }
                    else if (RB_rs232.Checked)
                    {
                        mySerialPort.WriteLine("H:W");
                    }

                }
                else if(GlobalMeasurementSettings.Instance.SelectedModel == "Vexta")
                {
                    
                }

            }
            catch (Exception Ex)
            {
                ShowMessage("ERROR", Ex.Message);
            }
      
        }

        private void Btn_stopmotor_Click(object sender, EventArgs e)
        {
            try
            {
                if (RB_gpib.Checked)
                {
                    myMMC.WriteString("L:E");
    
                }else if (RB_rs232.Checked)
                {
                    mySerialPort.WriteLine("L:E");
                }
                ShowMessage("INFO", "Stop Process Motor");
            }
            catch (Exception Ex)
            {
                ShowMessage("ERROR", Ex.Message);
            }
        }

        private void Btn_XLeft_Click(object sender, EventArgs e)
        {
            switch (ValueStepping()) {
                case "100":
                    MMC_Write("M:XP100");
                    ShowMessage("INFO", "M:XP100");
                    break;
                case "200":
                    MMC_Write("M:XP200");
                    ShowMessage("INFO", "M:XP200");
                    break;
                case "300":
                    MMC_Write("M:XP300");
                    ShowMessage("INFO", "M:XP300");
                    break;
                case "400":
                    MMC_Write("M:XP400");
                    ShowMessage("INFO", "M:XP400");
                    break;
                case "500":
                    MMC_Write("M:XP500");
                    ShowMessage("INFO", "M:XP500");
                    break;
                case "1000":
                    MMC_Write("M:XP1000");
                    ShowMessage("INFO", "M:XP1000");
                    break;
                default:
                    ShowMessage("ERROR",  "กรุณาเลือกสเต็ปการขับมอเตอร์ "+ ValueStepping());
                    break;
            }
        }

        private void Btn_YUp_Click(object sender, EventArgs e)
        {
            switch (ValueStepping())
            {
                case "100":
                    MMC_Write("M:YP100");
                    ShowMessage("INFO", "M:YP100");
                    break;
                case "200":
                    MMC_Write("M:YP200");
                    ShowMessage("INFO", "M:YP200");
                    break;
                case "300":
                    MMC_Write("M:YP300");
                    ShowMessage("INFO", "M:YP300");
                    break;
                case "400":
                    MMC_Write("M:YP400");
                    ShowMessage("INFO", "M:YP400");
                    break;
                case "500":
                    MMC_Write("M:YP500");
                    ShowMessage("INFO", "M:YP500");
                    break;
                case "1000":
                    MMC_Write("M:YP1000");
                    ShowMessage("INFO", "M:YP1000");
                    break;
                default:
                    ShowMessage("ERROR", "กรุณาเลือกสเต็ปการขับมอเตอร์ " + ValueStepping());
                    break;
            }
        }

        private void Btn_XRight_Click(object sender, EventArgs e)
        {
            switch (ValueStepping())
            {
                case "100":
                    MMC_Write("M:XP-100");
                    ShowMessage("INFO", "M:XP-100");
                    break;
                case "200":
                    MMC_Write("M:XP-200");
                    ShowMessage("INFO", "M:XP-200");
                    break;
                case "300":
                    MMC_Write("M:XP-300");
                    ShowMessage("INFO", "M:XP-300");
                    break;
                case "400":
                    MMC_Write("M:XP-400");
                    ShowMessage("INFO", "M:XP-400");
                    break;
                case "500":
                    MMC_Write("M:XP-500");
                    ShowMessage("INFO", "M:XP-500");
                    break;
                case "1000":
                    MMC_Write("M:XP-1000");
                    ShowMessage("INFO", "M:XP-1000");
                    break;
                default:
                    ShowMessage("ERROR", "กรุณาเลือกสเต็ปการขับมอเตอร์ " + ValueStepping());
                    break;

            }
        }

        private void Btn_YDown_Click(object sender, EventArgs e)
        {
            switch (ValueStepping())
            {
                case "100":
                    MMC_Write("M:YP-100");
                    ShowMessage("INFO", "M:YP-100");
                    break;
                case "200":
                    MMC_Write("M:YP-200");
                    ShowMessage("INFO", "M:YP-200");
                    break;
                case "300":
                    MMC_Write("M:YP-300");
                    ShowMessage("INFO", "M:YP-300");
                    break;
                case "400":
                    MMC_Write("M:YP-400");
                    ShowMessage("INFO", "M:YP-400");
                    break;
                case "500":
                    MMC_Write("M:YP-500");
                    ShowMessage("INFO", "M:YP-500");
                    break;
                case "1000":
                    MMC_Write("M:YP-1000");
                    ShowMessage("INFO", "M:YP-1000");
                    break;
                default:
                    ShowMessage("ERROR", "กรุณาเลือกสเต็ปการขับมอเตอร์ " + ValueStepping());
                    break;
            }
        }

        #endregion

        #region CalculateMovement 
        private static string MovementPositiveX(double MovestepX, string Unit)
        {
            if (Unit == "cm")
            {
                int MathValueX = (int)(((MovestepX * Math.Pow(10, -2)) * 1) / (2 * Math.Pow(10, -6)));
                Debug.WriteLine($"[Positive X Movement Value: ] {MathValueX} Step");
                return $"M:XP{MathValueX}";
            }
            else if (Unit == "mm")
            {
                int MathValueX = (int)(((MovestepX * Math.Pow(10, -3)) * 1) / (2 * Math.Pow(10, -6)));
                Debug.WriteLine($"[Positive X Movement Value: ] {MathValueX} Step");
                return $"M:XP{MathValueX}";

            }
            else if (Unit == "μm")
            {
                if ((MovestepX >= 2))
                {
                    int MathValueX = (int)(((MovestepX * Math.Pow(10, -6)) * 1) / (2 * Math.Pow(10, -6)));
                    Debug.WriteLine($"[Positive X Movement Value: ] {MathValueX} Step");
                    return $"M:XP{MathValueX}";
                }
            }

            return "ERROR: Value Begin 2 μm";
        }

        private static string MovementPositiveY(double MovestepY, string Unit)
        {
            if (Unit == "cm")
            {
                int MathValueY = (int)(((MovestepY * Math.Pow(10, -2)) * 1) / (2 * Math.Pow(10, -6))); 
                Debug.WriteLine($"[Positive Y Movement Value: ] {MathValueY} Step");
                return $"M:YP{MathValueY}";
            }
            else if (Unit == "mm")
            {
                int MathValueY = (int)(((MovestepY * Math.Pow(10, -3)) * 1) / (2 * Math.Pow(10, -6)));
                Debug.WriteLine($"[Positive Y Movement Value: ] {MathValueY} Step");
                return $"M:YP{MathValueY}";
                
            }else if (Unit == "μm")
            {
                if ((MovestepY >= 2))
                {
                    int MathValueY = (int)(((MovestepY * Math.Pow(10, -6)) * 1) / (2 * Math.Pow(10, -6)));
                    Debug.WriteLine($"[Positive Y Movement Value: ] {MathValueY} Step");
                    return $"M:YP{MathValueY}";
                }
            }

            return "ERROR: Value Begin 2 μm"; 
        }

        private static string MovementNegativeX(double MovestepX, string Unit)
        {
            if (Unit == "cm")
            {
                int MathValueX = (int)(((MovestepX * Math.Pow(10, -2)) * 1) / (2 * Math.Pow(10, -6)));
                Debug.WriteLine($"[Negative X Movement Value: ] {MathValueX} Step");
                return $"M:XP-{MathValueX}";
            }
            else if (Unit == "mm")
            {
                int MathValueX = (int)(((MovestepX * Math.Pow(10, -3)) * 1) / (2 * Math.Pow(10, -6)));
                Debug.WriteLine($"[Negative X Movement Value: ] {MathValueX} Step");
                return $"M:XP-{MathValueX}";

            }
            else if (Unit == "μm")
            {
                if ((MovestepX >= 2))
                {
                    int MathValueX = (int)(((MovestepX * Math.Pow(10, -6)) * 1) / (2 * Math.Pow(10, -6)));
                    Debug.WriteLine($"[Negative X Movement Value: ] {MathValueX} Step");
                    return $"M:XP-{MathValueX}";
                }
            }

            return "ERROR: Value Begin 2 μm";

        }

        #endregion

        #region Methods ScaningArea

        private async void Btn_runscaning_Click(object sender, EventArgs e)
        {
            try
            {
                //clear Textbox
                Reportdata.Clear();

                if (GlobalMeasurementSettings.Instance.SelectedModel == "Chuoseiki")
                {
                    //ตรวจสอบความถูกต้องข้อมูลการสแกนพื้นที่ ผ่านเมธอด IsValidScaningArea
                    if (!IsValidScaningArea(out ScanSettings settings))
                    {
                        return;
                    }
                    ////ตรวจสอบการตั้งค่าการวัดผ่านคลาส GlobalMeasurementSettings ในเครื่องมือวัด
                    //if (!ValidGlobalMeasurementSettings()) //ตรวจสอบการตั้งค่าการวัด
                    //{
                    //    return;
                    //}

                    //Run Setup Scaning สำหรับมอเตอร์ Chuoseiki
                    myMMC.WriteString("H:W");
                    await Task.Delay(5000);
                    myMMC.WriteString("M:WP5000  P-5000");  //<<--- ถอยหลังไปเริ่มต้นที่ชิดกำแพง Y = 0 cm & X = 1 cm
                    myMMC.WriteString("G:");
                    await Task.Delay(5000);

                    //---------------------------------Setup Measurement---------------------------------------------
                    SetupMeasurementCommand();

                    //Stopwatch จับเวลาในการสแกนพื้นที่
                    OnRunClicked?.Invoke();
                    BtnCancel_scaning.Enabled = true; //เปิดปุ่มยกเลิกสแกน
                    Btn_runscaning.Enabled = false; //ปีดปุ่มรันสแกน
                    UIControlDisabled(true); //ปิดการใช้งานปุ่มขณะรันสแกน

                    //---------------------------------Loop Scaning Area---------------------------------------------
                    //Report Area Calculate สรุปผลลัพธ์การคำนวณพื้นที่สแกนทั้งหมด
                    Reportdata.AppendText($"คำนวณผลลัพธ์ลูปที่สแกนของ X คือ {LoopAreaX} ลูป " + Environment.NewLine +
                                           $"คำนวณผลลัพธ์ลูปที่สแกนของ Y คือ {LoopAreaY} ลูป" + Environment.NewLine);
                    //<--สรุปผลลัพธ์สแกนทั้งหมดจากคำนวณ
                    // สร้างตารางตามค่าที่ผู้ใช้กำหนด
                    ScanGridInitializeRequested?.Invoke(settings.Rows, settings.Columns);


                    //โทเค็นสำหรับยกเลิกการทำงานของ Task
                    Scan_cts?.Dispose();
                    Scan_cts = new CancellationTokenSource();

                    //เริ่มต้นการเคลื่อนที่
                    await Task.Run(() => ScanningAreaProcess(settings, Scan_cts.Token), Scan_cts.Token);

                    //เมื่อสแกนเสร็จสิ้นหรือยกเลิกการทำงานแล้ว ให้เรียกใช้งาน OnCancelClicked เพื่อแจ้งให้ผู้ใช้ทราบ
                    Scan_cts.Cancel();
                    OnCancelClicked?.Invoke();
                    BtnCancel_scaning.Enabled = false; //ปิดปุ่มยกเลิกสแกน
                    Btn_runscaning.Enabled = true; //เปิดปุ่มรันสแกน
                    ShowMessage("INFO", $"[Process Completed]\t Value Stepping Motor: {ValueProcessX} {ValueProcessY} {ValueNegativeX}");

                }
                else if (GlobalMeasurementSettings.Instance.SelectedModel == "Vexta")
                {
                    //ตรวจสอบความถูกต้องข้อมูลการสแกนพื้นที่ ผ่านเมธอด IsValidScaningArea
                    if (!IsValidScaningArea(out ScanSettings settings))
                    {
                        return;
                    }

                    //---------------------------------Setup Measurement---------------------------------------------
                    //Run Measurement
                    //SetupMeasurementCommand();

                    //Stopwatch จับเวลาในการสแกนพื้นที่
                    OnRunClicked?.Invoke();
                    BtnCancel_scaning.Enabled = true; //เปิดปุ่มยกเลิกสแกน
                    Btn_runscaning.Enabled = false; //ปีดปุ่มรันสแกน
                    UIControlDisabled(true); //ปิดการใช้งานปุ่มขณะรันสแกน

                    //---------------------------------Loop Scaning Area---------------------------------------------
                    //Report Area Calculate สรุปผลลัพธ์การคำนวณพื้นที่สแกนทั้งหมด
                    Reportdata.AppendText($"คำนวณผลลัพธ์ลูปที่สแกนของ X คือ {LoopAreaX} ลูป " + Environment.NewLine +
                                           $"คำนวณผลลัพธ์ลูปที่สแกนของ Y คือ {LoopAreaY} ลูป" + Environment.NewLine);
                    //<--สรุปผลลัพธ์สแกนทั้งหมดจากคำนวณ
                    // สร้างตารางตามค่าที่ผู้ใช้กำหนด
                    ScanGridInitializeRequested?.Invoke(settings.Rows, settings.Columns);


                    //โทเค็นสำหรับยกเลิกการทำงานของ Task
                    Scan_cts?.Dispose();
                    Scan_cts = new CancellationTokenSource();

                    //เริ่มต้นการเคลื่อนที่
                    await Task.Run(() => ScanningAreaProcess(settings, Scan_cts.Token), Scan_cts.Token);

                   

                    //เมื่อสแกนเสร็จสิ้นหรือยกเลิกการทำงานแล้ว ให้เรียกใช้งาน OnCancelClicked เพื่อแจ้งให้ผู้ใช้ทราบ
                    Scan_cts.Cancel();
                    OnCancelClicked?.Invoke();
                    ShowMessage("INFO", $"[Process Completed]\t Value Stepping Motor: {ValueProcessX} {ValueProcessY} {ValueNegativeX}");

                }
                else
                {
                    ShowMessage("ERROR", "กรุณาเลือก Model ของ Stepping Motor");
                    return;
                }

               

            }
            catch(OperationCanceledException)
            {
                ShowMessage("INFO", "ยกเลิกการสแกนพื้นที่เรียบร้อยแล้ว");
            }
            catch (Exception Ex)
            { 
                ShowMessage("ERROR", $"กรุณาตรวจการเชื่อมต่อ \n {Ex.Message}");

            }
        }

        //เมธอดสำหรับการสแกนพื้นที่แบบ Loop ตามจำนวนแถวและคอลัมน์ที่กำหนด
        public async Task ScanningAreaProcess(ScanSettings scanSettings,CancellationToken token)
        {
            for (int y = 0; y < scanSettings.Rows; y++)
            {
                bool leftToRight = (y % 2 == 0);

                for (int i = 0; i < scanSettings.Columns; i++)
                {
                    int x = leftToRight ? i : scanSettings.Columns - 1 - i;

                    ScanStatusChanged?.Invoke(y, x, ScanCellStatus.Scanning);       // เหลือง

                    try
                    {
                        if(leftToRight)
                        {
                            //myMMC.WriteString(ValueProcessX);
                            //myMMC.WriteString("G:");
                        }
                        else
                        {
                            //myMMC.WriteString(ValueNegativeX);
                            //myMMC.WriteString("G:");
                        }
                        await Task.Delay(ValueTimer, token);

                        string result = await ReadMeasurementasync(token);
                        BeginInvoke(new Action(() => UpdateMeasurementUI(result)));
                        await Task.Delay(2000, token);

                        ScanStatusChanged?.Invoke(y, x, ScanCellStatus.Completed);  // เขียว
                    }
                    catch (OperationCanceledException)
                    {
                        ScanStatusChanged?.Invoke(y, x, ScanCellStatus.Cancelled);  // ส้ม
                        throw;
                    }
                    catch
                    {
                        ScanStatusChanged?.Invoke(y, x, ScanCellStatus.Error);      // แดง
                        throw;
                    }
                }

                //myMMC.WriteString(ValueProcessY);
                //myMMC.WriteString("G:");
                await Task.Delay(ValueTimer, token);
            }

        }

        #endregion

        private void BtnCancel_scaning_Click(object sender, EventArgs e)
        {
            Scan_cts.Cancel();
            OnCancelClicked?.Invoke();

            Btn_runscaning.Enabled = true;
            BtnCancel_scaning.Enabled = false;
            UIControlDisabled(false); //เปิดการใช้งานปุ่มหลังยกเลิกสแกน
        }

        private void Btn_SCPItest_Click(object sender, EventArgs e)
        {
            SetupMeasurementCommand();
        }

        private void Btn_QueryResolution_Click(object sender, EventArgs e)
        {
            try
            {
                myDMM.WriteString("VOLT:DC:RESolution?");
                string QueryDmm = myDMM.ReadString();
                ShowMessage("INFO", QueryDmm);
            }
            catch (Exception Ex)
            {
                ShowMessage("ERROR", "Can't Query Resolution \n " + Ex.Message);

            }
        }

        //--------------------------------Textbox KeyPress Event---------------------------------------------
        //เมธอดตรวจสอบการกรอกข้อมูลให้เป็นตัวเลขเท่านั้น
        private void totalAreaXTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsDigit(e.KeyChar) && e.KeyChar != (char)Keys.Back;
        }

        private void totalAreaYTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsDigit(e.KeyChar) && e.KeyChar != (char)Keys.Back;
        }

        private void moveStepXTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsDigit(e.KeyChar) && e.KeyChar != (char)Keys.Back && e.KeyChar != '.';
        }

        private void moveStepYTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsDigit(e.KeyChar) && e.KeyChar != (char)Keys.Back && e.KeyChar != '.';
        }

    }
}
