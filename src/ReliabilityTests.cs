using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace ChargeviewNative
{
    static class ReliabilityTests
    {
        static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        public static int Run()
        {
            try {
                DateTime start=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
                var p=new Preferences();var b=new Battery("test","simulation"){Level=62,Stale=false};
                for(int i=0;i<=40;i++){b.Level=62-i/10;p.Observe(b,start.AddMinutes(i));}
                Check(b.Estimate!="Estimating…","Discharge trend must learn after sufficient observations.");
                double learned=p.History[b.Name].LearnedHoursPerPoint;
                b.Level++;p.Observe(b,start.AddMinutes(41));
                Check(p.History[b.Name].LearnedHoursPerPoint>0,"One-point upward fluctuation must not erase learning.");
                learned=p.History[b.Name].LearnedHoursPerPoint;
                var serializer=new DataContractJsonSerializer(typeof(Preferences));Preferences restored;
                p.MouseWarning=35;p.KeyboardWarning=0;
                using(var stream=new MemoryStream()){serializer.WriteObject(stream,p);stream.Position=0;restored=(Preferences)serializer.ReadObject(stream);}
                Check(restored.WarningFor(0)==35 && restored.WarningFor(1)==0,"Warning thresholds must persist independently, including Off.");
                using(var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"Interval\":60}")))
                {
                    var old=(Preferences)serializer.ReadObject(stream);
                    Check(old.MouseWarning==20 && old.KeyboardWarning==20,"Existing preferences must default to 20% per device.");
                }
                b.Level=55;restored.Observe(b,start.AddDays(1));
                Check(b.Estimate!="Estimating…","Restart must retain the learned discharge rate.");
                Check(restored.History[b.Name].ActiveSeconds==0,"Shutdown gap must not count as usage.");
                b.Stale=true;restored.Observe(b,start.AddDays(1).AddMinutes(1));Check(b.Estimate=="","Stale readings must hide estimates.");
                b.Stale=false;b.Level=54;restored.Observe(b,start.AddDays(1).AddMinutes(2));
                Check(restored.History[b.Name].LearnedHoursPerPoint==learned,"Disconnect must preserve learning.");
                b.Charging=true;b.Level=60;restored.Observe(b,start.AddDays(1).AddMinutes(3));Check(b.Estimate=="Estimating…","Discharge estimate must not appear during charging.");
                for(int i=1;i<=10;i++){b.Level=60+i/2;restored.Observe(b,start.AddDays(1).AddMinutes(3+i));}
                Check(b.Estimate.Contains("to full"),"Charging trend must produce charge-time estimate.");
                b.Charging=false;b.Level=65;restored.Observe(b,start.AddDays(1).AddMinutes(14));Check(b.Estimate.Contains("left"),"Unplugging must restore discharge estimate.");
                var customAlerts=new BatteryAlerts();
                var mouseWarning=new Battery("mouse warning","simulation"){Level=30,Stale=false};
                var keyboardWarning=new Battery("keyboard warning","simulation"){Level=0,Stale=false};
                string customAlert=customAlerts.Observe(mouseWarning,35);
                Check(customAlert!=null && customAlerts.Observe(keyboardWarning,0)==null,"Each device must apply its own warning threshold.");
                customAlerts.Hold(mouseWarning,customAlert);
                Check(customAlerts.TakePending(new[]{mouseWarning,keyboardWarning},index=>index==0?25:0)==null,
                    "Deferred alerts must respect the current warning threshold.");
                var alerts=new BatteryAlerts();b.Level=20;
                Check(alerts.Observe(b)!=null,"Low level must notify.");Check(alerts.Observe(b)==null,"Low alert must not repeat.");
                b.Level=26;alerts.Observe(b);b.Level=20;Check(alerts.Observe(b)!=null,"Recovered battery must rearm low alert.");
                b.Charging=true;b.Level=98;alerts.Observe(b);b.Stale=true;alerts.Observe(b);b.Stale=false;b.Level=100;
                Check(alerts.Observe(b)==null,"Reconnect at 100 must not announce a completed charge.");
                b.Level=99;alerts.Observe(b);b.Level=100;Check(alerts.Observe(b)!=null,"Fresh charging transition must notify.");
                Check(alerts.Observe(b)==null,"Full charge must notify only once.");
                alerts.Hold(b,"full");b.Stale=true;alerts.Observe(b);Check(alerts.TakePending(new[]{b})==null,"Stale alerts must not be delivered after fullscreen ends.");b.Stale=false;
                b.ChargingKnown=false;b.Level=99;alerts.Observe(b);b.Level=100;Check(alerts.Observe(b)==null,"Unknown charging must not announce full.");
                b.Level=-1;restored.Observe(b);Check(b.Estimate=="","Disconnected devices must hide estimates.");
                var removed=new Battery("removed mouse","simulation"){Level=79,Charging=true,Stale=true,DpiX=1600,DpiY=1600,Rate=500,Slot=1};
                Hardware.Mouse(new System.Collections.Generic.List<HidDevice>(),removed,System.Threading.CancellationToken.None);
                Check(removed.Status=="Disconnected" && !removed.Stale,"Absent receiver must not become Reading unavailable in the publisher.");
                Check(removed.Level==-1 && !removed.Charging && removed.Estimate=="" && removed.DpiX==0 && removed.Rate==0,"Removed receiver must clear battery, charge, estimate, and setup.");
                restored.Observe(removed);Check(removed.Status=="Disconnected","Estimate observation must preserve disconnected status.");
                return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
    }
}
