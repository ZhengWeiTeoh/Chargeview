using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ChargeviewNative
{
    // Pure transition policy: only fresh, known charging states can complete a charge.
    sealed class BatteryAlerts
    {
        readonly HashSet<string> low=new HashSet<string>();
        readonly HashSet<string> charging=new HashSet<string>();
        readonly Dictionary<string,string> pending=new Dictionary<string,string>();
        public bool HasPending {get{return pending.Count>0;}}
        public void ResetWarning(string key)
        {
            low.Remove(key);
            string message;
            if(pending.TryGetValue(key,out message) && message.StartsWith(key+" is low: ",StringComparison.Ordinal))
                pending.Remove(key);
        }
        public string Observe(Battery battery,int threshold=20)
        {
            string key=battery.Name;
            if(battery.Stale || battery.Level<0) {charging.Remove(key);pending.Remove(key);return null;}
            if(battery.Charging || battery.Level>threshold+5)low.Remove(key);
            if((battery.Charging && battery.Level<100) || (!battery.Charging && battery.Level>threshold))pending.Remove(key);
            string alert=null;
            if(threshold>0 && !battery.Charging && battery.Level<=threshold && low.Add(key))alert=key+" is low: "+battery.Level+"%.";
            if(battery.ChargingKnown && battery.Charging && battery.Level>=100 && charging.Contains(key))alert=key+" is fully charged.";
            if(battery.ChargingKnown && battery.Charging && battery.Level<100)charging.Add(key);else charging.Remove(key);
            return alert;
        }
        public void Hold(Battery battery,string text){pending[battery.Name]=text;}
        public string TakePending(Battery[] batteries,Func<int,int> warningFor=null)
        {
            for(int index=0;index<batteries.Length;index++) {
                var battery=batteries[index];
                int threshold=warningFor==null?20:warningFor(index);
                string text;
                if(!pending.TryGetValue(battery.Name,out text))continue;
                pending.Remove(battery.Name);
                if(battery.Stale || battery.Level<0)continue;
                bool isLow=text.StartsWith(battery.Name+" is low: ",StringComparison.Ordinal);
                if(isLow && !battery.Charging && threshold>0 && battery.Level<=threshold)
                    return battery.Name+" is low: "+battery.Level+"%.";
                if(!isLow && battery.ChargingKnown && battery.Charging && battery.Level==100)return text;
            }
            return null;
        }
        public void BreakContinuity(){charging.Clear();pending.Clear();}
    }
    static class FullscreenState
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect rect);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,System.Text.StringBuilder name,int count);
        [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
        public static bool Active()
        {
            IntPtr window=GetForegroundWindow();Rect r;
            var name=new System.Text.StringBuilder(128);GetClassName(window,name,name.Capacity);
            if(name.ToString()=="Progman" || name.ToString()=="WorkerW" || !GetWindowRect(window,out r))return false;
            Rectangle bounds=Screen.FromHandle(window).Bounds;
            return r.Left<=bounds.Left && r.Top<=bounds.Top && r.Right>=bounds.Right && r.Bottom>=bounds.Bottom;
        }
    }
}
