using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ChargeviewNative
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string text);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        const uint Broadcast=0xffff;
        [STAThread] static int Main(string[] args)
        {
            try
            {
                if (args.Contains("--self-test")) return SelfTest.Run();
                if (args.Contains("--test-logic")) return ReliabilityTests.Run();
                if (args.Contains("--startup") && !Startup.Enabled()) return 0;
                uint show=RegisterWindowMessage("ChargeviewNative.Show");
                if(args.Contains("--stop"))
                {
                    EventWaitHandle signal;
                    if(EventWaitHandle.TryOpenExisting(@"Local\ChargeviewNative.StopSignal",out signal))
                        using(signal) signal.Set();
                    return 0;
                }
                using (var mutex=new Mutex(false,@"Local\ChargeviewNative.Singleton"))
                {
                    bool owned;
                    try {owned=mutex.WaitOne(0);} catch(AbandonedMutexException){owned=true;}
                    if (!owned)
                    {
                        if (!args.Contains("--startup") && !args.Contains("--tray"))
                        {
                            EventWaitHandle signal;
                            if(EventWaitHandle.TryOpenExisting(@"Local\ChargeviewNative.ShowSignal",out signal))
                                using(signal)signal.Set();
                        }
                        return 0;
                    }
                    try
                    {
                        try {SetProcessDpiAwarenessContext(new IntPtr(-4));} catch(EntryPointNotFoundException){SetProcessDPIAware();}
                        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                        Application.Run(new MainWindow(show,args.Contains("--tray") || args.Contains("--startup")));
                    }
                    finally {mutex.ReleaseMutex();}
                }
                return 0;
            }
            catch(Exception error) {MessageBox.Show(error.Message,"Chargeview Native",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
        }
    }

    sealed class MainWindow : Form
    {
        readonly NotifyIcon tray=new NotifyIcon();
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly EventWaitHandle exitSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ChargeviewNative.StopSignal");
        readonly EventWaitHandle showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ChargeviewNative.ShowSignal");
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly uint showMessage;
        readonly uint stopMessage;
        readonly bool hidden;
        readonly Preferences preferences=Preferences.Load();
        readonly Battery[] readings={new Battery("Rapoo VT3 V2","Rapoo HID telemetry"),new Battery("WOBKEY Crush80","Windows Bluetooth LE")};
        readonly PopupSurface view=new PopupSurface();
        Form menu;
        Fade animation;
        Icon ownedIcon;
        readonly BatteryAlerts alerts=new BatteryAlerts();
        Windows.Devices.Enumeration.DeviceWatcher bluetoothWatcher;
        bool mouseLoading,keyboardLoading,exiting,suspended,showingSettings,firstVisibility=true;
        int deviceChanged;
        int powerGeneration;
        DateTime eventDue,lastSave=DateTime.UtcNow,nextMouse,nextKeyboard;
        int mouseFailures,keyboardFailures;
        string iconKey;
        readonly bool[] pendingRefresh=new bool[2];
        int profileTicks;
        Screen displayScreen=Screen.PrimaryScreen;

        public MainWindow(uint message,bool startHidden)
        {
            showMessage=message;hidden=startHidden;
            stopMessage=RegisterWindowMessage("ChargeviewNative.Stop");
            Text="Chargeview Native";BackColor=Artwork.Color("#171429");ForeColor=Color.White;
            FormBorderStyle=FormBorderStyle.None;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;KeyPreview=true;
            Controls.Add(view);view.Dock=DockStyle.Fill;view.Readings=readings;view.Interval=preferences.Interval;
            PositionPanel();
            animation=new Fade(this);
            view.Command=HandleCommand;
            KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)animation.To(0,Hide);};
            tray.Text="Chargeview Native";
            tray.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Left)OpenPanel();else if(e.Button==MouseButtons.Right)OpenMenu();};
            UpdateView();tray.Visible=true;
            timer.Interval=1000;timer.Tick+=(s,e)=>
            {
                if(exitSignal.WaitOne(0)){Exit();return;}
                if(showSignal.WaitOne(0))OpenPanel();
                if(Interlocked.Exchange(ref deviceChanged,0)!=0)eventDue=DateTime.UtcNow.AddSeconds(2);
                if(eventDue!=DateTime.MinValue && DateTime.UtcNow>=eventDue){eventDue=DateTime.MinValue;RefreshBattery();}
                if(suspended)return;
                profileTicks++;
                if(profileTicks%preferences.Interval==0) RefreshBattery(false);
                else if(Visible && !showingSettings && profileTicks%2==0) RefreshSetup();
                if(DateTime.UtcNow-lastSave>TimeSpan.FromMinutes(5))Save();
                if(preferences.Notifications && alerts.HasPending && (!preferences.QuietFullscreen || !FullscreenState.Active())) {
                    string pending=alerts.TakePending(readings,preferences.WarningFor);if(pending!=null)Notify(pending);
                }
            };timer.Start();
            Microsoft.Win32.SystemEvents.PowerModeChanged+=PowerChanged;
            try {
                bluetoothWatcher=Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                    Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
                    new[]{"System.Devices.Aep.IsConnected"},Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint);
                bluetoothWatcher.Added+=(s,e)=>Interlocked.Exchange(ref deviceChanged,1);
                bluetoothWatcher.Updated+=(s,e)=>Interlocked.Exchange(ref deviceChanged,1);
                bluetoothWatcher.Removed+=(s,e)=>Interlocked.Exchange(ref deviceChanged,1);
                bluetoothWatcher.Start();
            }catch(Exception){} // Interval refresh remains available if notifications are unsupported.
            Shown+=(s,e)=>{PositionPanel();RefreshBattery();};
            FormClosing+=(s,e)=>{if(!exiting){e.Cancel=true;animation.To(0,Hide);}};
        }
        protected override void SetVisibleCore(bool value)
        {
            if(firstVisibility && value)
            {
                firstVisibility=false;
                if(hidden)
                {
                    if(!IsHandleCreated)CreateHandle();
                    BeginInvoke(new Action(()=>RefreshBattery()));
                    value=false;
                }
            }
            base.SetVisibleCore(value);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(view!=null)PopupPlacement.Round(this,view.ScaleFactor,18);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(!Visible && view!=null)view.ReleaseArtwork();
        }
        protected override void WndProc(ref Message message)
        {
            if(message.Msg==0x02E0)
            {
                if(!view.Placing)
                {
                    var bounds=((PopupPlacement.NativeRect)Marshal.PtrToStructure(message.LParam,typeof(PopupPlacement.NativeRect))).Rectangle;
                    displayScreen=Screen.FromRectangle(bounds);
                    PositionPanel((message.WParam.ToInt64()&0xffff)/96f);
                }
                message.Result=IntPtr.Zero;return;
            }
            if(message.Msg==showMessage)OpenPanel();
            if(message.Msg==stopMessage){Exit();return;}
            int kind=message.Msg;
            base.WndProc(ref message);
            if(kind==0x0219 && (message.WParam.ToInt64()==0x8000 || message.WParam.ToInt64()==0x8004 || message.WParam.ToInt64()==7))
            {
                Hardware.InvalidateMouseInterfaces();
                Interlocked.Exchange(ref deviceChanged,1);
            }
            if((kind==0x007E || kind==0x001A) && IsHandleCreated && !exiting)
                BeginInvoke(new Action(()=>{
                    if(exiting)return;
                    displayScreen=Screen.PrimaryScreen;PositionPanel();UpdateView();
                }));
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string text);
        void Open(string target){try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}catch(Exception error){MessageBox.Show(this,error.Message);}}
        void HandleCommand(string command)
        {
            if(command=="close"){animation.To(0,Hide);return;}
            if(command=="refresh"){Hardware.InvalidateMouseInterfaces();RefreshBattery();return;}
            if(command=="settings"){ToggleSettings(!showingSettings);return;}
            if(command=="back"){ToggleSettings(false);return;}
            if(command=="hub"){Open("https://hub.rapoo.com/home");return;}
            if(command=="tray"){Open("ms-settings:taskbar");return;}
            if(command=="diagnostics"){new Diagnostics().Show(this);return;}
            if(command=="notifications" || command=="quiet") {
                if(command=="notifications")preferences.Notifications=!preferences.Notifications;else preferences.QuietFullscreen=!preferences.QuietFullscreen;
                view.Notifications=preferences.Notifications;view.QuietFullscreen=preferences.QuietFullscreen;Save();view.Invalidate();return;
            }
            if(command.StartsWith("warning:",StringComparison.Ordinal))
            {
                var parts=command.Split(':');
                int index=parts[1]=="0"?0:1;
                int threshold=Preferences.ClampWarning(preferences.WarningFor(index)+(parts[2]=="up"?5:-5));
                if(index==0) view.MouseWarning=preferences.MouseWarning=threshold;
                else view.KeyboardWarning=preferences.KeyboardWarning=threshold;
                alerts.ResetWarning(readings[index].Name);
                Save();
                view.Invalidate();
                return;
            }
            if(command=="startup")
            {
                try{Startup.Set(!Startup.Enabled());}
                catch(Exception error){MessageBox.Show(this,error.Message,"Startup");}
                view.StartupEnabled=Startup.Enabled();view.Invalidate();return;
            }
            if(command.StartsWith("interval:"))
            {
                int value;
                if(int.TryParse(command.Substring(9),out value) && new[]{30,60,120,300,600}.Contains(value))
                {preferences.Interval=value;view.Interval=value;Save();view.Invalidate();}
            }
        }
        void ToggleSettings(bool show)
        {
            showingSettings=show;view.Mode=show?1:0;view.Interval=preferences.Interval;
            view.Notifications=preferences.Notifications;view.QuietFullscreen=preferences.QuietFullscreen;
            view.MouseWarning=preferences.MouseWarning;view.KeyboardWarning=preferences.KeyboardWarning;
            if(show)view.StartupEnabled=Startup.Enabled();
            PositionPanel();view.Invalidate();if(!show)RefreshSetup();
        }
        void OpenPanel()
        {
            if(menu!=null)menu.Close();
            displayScreen=Screen.FromPoint(Cursor.Position);
            ToggleSettings(false);
            bool fresh=!Visible;if(fresh)Opacity=0;
            Show();PositionPanel();Activate();animation.To(1);RefreshBattery();
        }
        void OpenMenu()
        {
            if(menu!=null)menu.Close();
            var surface=new PopupSurface{Mode=2,Readings=readings,BackColor=Artwork.Color("#131217")};
            var popup=new PopupMenu(surface,Cursor.Position);
            menu=popup;
            var fade=new Fade(popup);
            surface.Command=command=>{
                fade.To(0,()=>{
                    popup.Close();
                    if(command=="exit"){Exit();return;}
                    if(command=="refresh"){Hardware.InvalidateMouseInterfaces();RefreshBattery();return;}
                    if(command=="devices" || command=="settings"){OpenPanel();if(command=="settings")ToggleSettings(true);}
                });
            };
            popup.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)fade.To(0,popup.Close);};
            popup.Deactivate+=(s,e)=>{if(!popup.IsDisposed)fade.To(0,popup.Close);};
            popup.FormClosed+=(s,e)=>{if(menu==popup)menu=null;};
            popup.Show();popup.Activate();fade.To(1);
        }
        void PositionPanel(float? scale=null)
        {
            PopupPlacement.Place(this,view,showingSettings?new Size(365,423):new Size(556,412),displayScreen,null,scale);
        }
        void Save(){try{preferences.Save();lastSave=DateTime.UtcNow;}catch(Exception error){if(Environment.GetCommandLineArgs().Contains("--debug"))Trace.WriteLine(error);}}
        async void RefreshSetup()
        {
            if(mouseLoading || exiting || suspended) return;
            mouseLoading=true;
            int generation=powerGeneration;
            var mouse=readings[0].Copy();
            try
            {
                await Task.Run(()=>{
                    var devices=Hardware.MouseInterfaces();
                    var status=Hardware.FindMouseStatus(devices);
                    if(status!=null)Hardware.ReadSetup(devices,status,mouse,stop.Token);
                });
                if(!exiting && !suspended && generation==powerGeneration){readings[0].DpiX=mouse.DpiX;readings[0].DpiY=mouse.DpiY;readings[0].Slot=mouse.Slot;readings[0].Rate=mouse.Rate;UpdateView();}
            }
            catch(Exception){}
            finally{mouseLoading=false;QueueRefresh(0);}
        }
        void RefreshBattery(bool force=true)
        {
            if(exiting || suspended)return;
            if(force){nextMouse=DateTime.MinValue;nextKeyboard=DateTime.MinValue;if(mouseLoading)pendingRefresh[0]=true;if(keyboardLoading)pendingRefresh[1]=true;}
            RefreshDevice(0);RefreshDevice(1);
        }
        async void RefreshDevice(int index)
        {
            if(exiting || suspended || (index==0?mouseLoading || DateTime.UtcNow<nextMouse:keyboardLoading || DateTime.UtcNow<nextKeyboard))return;
            if(index==0)mouseLoading=true;else keyboardLoading=true;
            int generation=powerGeneration;
            var battery=readings[index].Copy();battery.Stale=true;battery.Estimate="";battery.Charging=false;
            bool failed=false;
            try
            {
                await Task.Run(async ()=>{
                    if(index==0)Hardware.Mouse(Hardware.MouseInterfaces(),battery,stop.Token);
                    else await BluetoothBattery.Read(battery);
                });
                failed=battery.Stale;
            }
            catch(Exception){failed=true;battery.Status="Reading unavailable";battery.Stale=true;}
            finally{
                if(index==0)mouseLoading=false;else keyboardLoading=false;
                QueueRefresh(index);
            }
            if(exiting || suspended || generation!=powerGeneration)return;
            int failures=failed?Math.Min(6,(index==0?mouseFailures:keyboardFailures)+1):0;
            DateTime next=DateTime.UtcNow.AddSeconds(failed?Math.Max(preferences.Interval,Math.Min(600,15*Math.Pow(2,failures))):preferences.Interval);
            if(index==0){mouseFailures=failures;nextMouse=next;}else{keyboardFailures=failures;nextKeyboard=next;}
            if(battery.Stale)battery.Status=battery.Level>=0?"Last reported · no fresh reading":"Reading unavailable";
            readings[index]=battery;preferences.Observe(battery);
            string alert=alerts.Observe(battery,preferences.WarningFor(index));
            if(alert!=null && preferences.Notifications) {
                if(preferences.QuietFullscreen && FullscreenState.Active())alerts.Hold(battery,alert);else Notify(alert);
            }
            UpdateView();
        }
        void QueueRefresh(int index)
        {
            if(!pendingRefresh[index] || exiting || suspended)return;
            pendingRefresh[index]=false;
            BeginInvoke(new Action(()=>{if(index==0)nextMouse=DateTime.MinValue;else nextKeyboard=DateTime.MinValue;RefreshDevice(index);}));
        }
        void Notify(string text){tray.ShowBalloonTip(8000,"Chargeview",text,ToolTipIcon.Info);}
        void PowerChanged(object sender,Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if(exiting || !IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>{
                if(exiting)return;
                if(e.Mode==Microsoft.Win32.PowerModes.Suspend){suspended=true;powerGeneration++;}
                else if(e.Mode==Microsoft.Win32.PowerModes.Resume){suspended=false;powerGeneration++;Hardware.InvalidateMouseInterfaces();}
                if(suspended){foreach(var b in readings){b.Stale=true;preferences.Observe(b);}alerts.BreakContinuity();Save();}
                else if(e.Mode==Microsoft.Win32.PowerModes.Resume){Interlocked.Exchange(ref deviceChanged,1);}
            }));}catch(InvalidOperationException){}
        }
        void UpdateView()
        {
            view.Readings=readings;view.Invalidate();
            if(menu!=null && !menu.IsDisposed)
            {
                var surface=menu.Controls.OfType<PopupSurface>().FirstOrDefault();
                if(surface!=null){surface.Readings=readings;surface.Invalidate();}
            }
            string key=String.Join("|",readings.Select(b=>b.Level+":"+b.Charging))+":"+SystemInformation.SmallIconSize+":"+Screen.PrimaryScreen.Bounds;
            if(iconKey!=key){
                Icon next=DrawTray(readings);
                tray.Icon=next;if(ownedIcon!=null)ownedIcon.Dispose();ownedIcon=next;iconKey=key;
            }
            string text=String.Join("\n",readings.Select(b=>b.Name+": "+(b.Level<0?b.Status:b.Level+"% · "+(b.Stale?"Last known":b.Estimate))));
            tray.Text="Chargeview Native";TrayTooltip.Set(tray,text);
        }
        public static Color BatteryColor(Battery b)
        {return Artwork.Color(b.Charging?"#67c6ff":b.Level<0?"#a6b4c7":b.Level>=60?"#71e2ab":b.Level>=30?"#ffcf70":"#ff8590");}
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string name,string caption);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index,uint dpi);
        static Icon DrawTray(Battery[] states)
        {
            int size=SystemInformation.SmallIconSize.Width;
            try
            {
                IntPtr taskbar=FindWindow("Shell_TrayWnd",null);
                uint dpi=taskbar==IntPtr.Zero?96:GetDpiForWindow(taskbar);
                int requested=GetSystemMetricsForDpi(49,dpi);
                if(requested>0)size=requested;
            }
            catch(EntryPointNotFoundException){}
            using(var bitmap=Artwork.Tray(states,Math.Max(16,size)))
            {
                IntPtr handle=bitmap.GetHicon();
                try{return (Icon)Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
            }
        }
        void Exit(){if(exiting)return;exiting=true;Save();if(menu!=null)menu.Close();stop.Cancel();timer.Stop();tray.Visible=false;tray.Dispose();if(ownedIcon!=null)ownedIcon.Dispose();Close();}
        protected override void Dispose(bool disposing)
        {
            if(disposing){Microsoft.Win32.SystemEvents.PowerModeChanged-=PowerChanged;if(bluetoothWatcher!=null){try{bluetoothWatcher.Stop();}catch(Exception){}bluetoothWatcher=null;}timer.Dispose();exitSignal.Dispose();showSignal.Dispose();tray.Dispose();}
            base.Dispose(disposing);
        }
    }

    static class DeviceCard
    {
        internal static GraphicsPath Rounded(Rectangle r,int radius)
        {
            int d=radius*2;var p=new GraphicsPath();p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
    }
}
