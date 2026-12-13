using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace ChargeviewNative
{
    [DataContract] sealed class TrendPoint
    {
        [DataMember] public double Seconds;
        [DataMember] public int Level;
    }
    [DataContract] sealed class Sample
    {
        [DataMember] public DateTime Time;
        [DataMember] public int Level;
        [DataMember] public bool Charging;
        [DataMember] public double Seconds, Points, LearnedHoursPerPoint;
        [DataMember] public List<TrendPoint> Trend=new List<TrendPoint>();
        [DataMember] public double ActiveSeconds;
        public bool Continuous;
    }
    sealed class Battery
    {
        public string Name,Source,Status="Waiting for data",Estimate="Estimating…";
        public int Level=-1,DpiX,DpiY,Slot,Rate;
        public bool Charging,ChargingKnown=true,Stale=true;
        public DateTime? LastUpdate;
        public Battery(string name,string source){Name=name;Source=source;}
        public Battery Copy(){return (Battery)MemberwiseClone();}
        public void Disconnect()
        {
            Level=-1;Status="Disconnected";Estimate="";Charging=false;Stale=false;LastUpdate=null;
            DpiX=0;DpiY=0;Slot=0;Rate=0;
        }
    }
    [DataContract] sealed class LegacySample
    {
        [DataMember] public string updated { get; set; }
        [DataMember] public int level { get; set; }
        [DataMember] public bool charging { get; set; }
        [DataMember] public double[][] runtime { get; set; }
    }
    [DataContract] sealed class Preferences
    {
        [DataMember] public int Interval=60;
        [DataMember] public Dictionary<string,Sample> History=new Dictionary<string,Sample>();
        [DataMember] public bool Notifications=true,QuietFullscreen=true;
        [DataMember] public int MouseWarning=20,KeyboardWarning=20;
        [OnDeserializing] void Defaults(StreamingContext context)
        {
            Notifications=true;
            QuietFullscreen=true;
            MouseWarning=KeyboardWarning=20;
        }
        public int WarningFor(int index){return index==0?MouseWarning:KeyboardWarning;}
        public static int ClampWarning(int value){return Math.Max(0,Math.Min(50,value));}
        public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChargeviewNative");
        public static Preferences Load()
        {
            try { return LoadSaved(); }
            catch (Exception)
            {
                var preferences=new Preferences();
                ImportLegacy(preferences);return preferences;
            }
        }
        static Preferences LoadSaved()
        {
            foreach(string name in new[]{"preferences.json","preferences.json.bak"})
            try { using (var stream=File.OpenRead(Path.Combine(Folder,name))) {
                var loaded=(Preferences)new DataContractJsonSerializer(typeof(Preferences)).ReadObject(stream);
                loaded.Interval=new[]{30,60,120,300,600}.Contains(loaded.Interval)?loaded.Interval:60;
                loaded.MouseWarning=ClampWarning(loaded.MouseWarning);
                loaded.KeyboardWarning=ClampWarning(loaded.KeyboardWarning);
                if(loaded.History==null)loaded.History=new Dictionary<string,Sample>();
                foreach(var sample in loaded.History.Values) {
                    sample.Continuous=false;
                    if(sample.Trend==null)sample.Trend=new List<TrendPoint>();
                    if(Double.IsNaN(sample.LearnedHoursPerPoint) || Double.IsInfinity(sample.LearnedHoursPerPoint) || sample.LearnedHoursPerPoint<0)sample.LearnedHoursPerPoint=0;
                    if(sample.Trend.Count>128)sample.Trend=sample.Trend.Skip(sample.Trend.Count-128).ToList();
                }
                return loaded;
            } }
            catch(Exception){}
            throw new IOException("No saved preferences available.");
        }
        static void ImportLegacy(Preferences preferences)
        {
                try
                {
                    string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DeskCharge","battery.json");
                    using(var stream=File.OpenRead(file))
                    {
                        var serializer=new DataContractJsonSerializer(typeof(Dictionary<string,LegacySample>),new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true});
                        var legacy=(Dictionary<string,LegacySample>)serializer.ReadObject(stream);
                        foreach(var pair in legacy)
                        {
                            var value=pair.Value;
                            DateTime time;
                            if(value.level<0 || value.level>100 || !DateTime.TryParse(value.updated,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time))continue;
                            double seconds=value.runtime==null?0:value.runtime.Where(b=>b.Length==3 && b[1]>=0 && b[2]>=0).Sum(b=>b[1]);
                            double points=value.runtime==null?0:value.runtime.Where(b=>b.Length==3 && b[1]>=0 && b[2]>=0).Sum(b=>b[2]);
                            preferences.History[pair.Key]=new Sample{Time=time.ToUniversalTime(),Level=value.level,Charging=value.charging,Seconds=seconds,Points=points,LearnedHoursPerPoint=!value.charging && seconds>=1800 && points>=2?seconds/points/3600:0};
                        }
                    }
                }
                catch(Exception){}
        }
        public void Save()
        {
            Directory.CreateDirectory(Folder);
            string file=Path.Combine(Folder,"preferences.json"),temporary=file+".tmp";
            using (var stream=File.Create(temporary)) new DataContractJsonSerializer(typeof(Preferences)).WriteObject(stream,this);
            if (File.Exists(file)) File.Replace(temporary,file,file+".bak");else File.Move(temporary,file);
        }
        public void Observe(Battery battery)
        {
            Observe(battery,DateTime.UtcNow);
        }
        public void Observe(Battery battery,DateTime now)
        {
            Sample previous;
            History.TryGetValue(battery.Name,out previous);
            if(battery.Level<0 || battery.Stale) {
                if(previous!=null)previous.Continuous=false;
                battery.Estimate="";battery.Charging=false;return;
            }
            var sample=new Sample {Time=now,Level=battery.Level,Charging=battery.Charging};
            sample.Continuous=true;
            if (previous!=null)
            {
                sample.LearnedHoursPerPoint=previous.LearnedHoursPerPoint;
                if (previous.Charging==battery.Charging)
                {
                    sample.Seconds=previous.Seconds; sample.Points=previous.Points;
                    sample.ActiveSeconds=previous.ActiveSeconds;
                    sample.Trend=previous.Trend??new List<TrendPoint>();
                    double elapsed=(now-previous.Time).TotalSeconds;
                    int difference=battery.Charging ? battery.Level-previous.Level : previous.Level-battery.Level;
                    if (previous.Continuous && elapsed>0 && elapsed<=Math.Max(180,Interval*3))
                    {
                        sample.ActiveSeconds+=elapsed;
                        if(difference>=0){sample.Seconds+=elapsed;sample.Points+=difference;}
                    }
                    else {sample.Trend=new List<TrendPoint>();sample.ActiveSeconds=0;sample.Seconds=0;sample.Points=0;}
                    if(difference<=-3){sample.Trend=new List<TrendPoint>();sample.ActiveSeconds=0;sample.Seconds=0;sample.Points=0;}
                    if (battery.Charging && elapsed>Math.Max(180,Interval*3)) {sample.Seconds=0;sample.Points=0;}
                }
            }
            if(sample.Trend.Count==0 || (battery.Charging?battery.Level>sample.Trend.Last().Level:battery.Level<sample.Trend.Last().Level))
                sample.Trend.Add(new TrendPoint{Seconds=sample.ActiveSeconds,Level=battery.Level});
            if(sample.Trend.Count>128)sample.Trend.RemoveRange(0,sample.Trend.Count-128);
            double rate=TrendRate(sample,battery.Charging, battery.Charging?300:1800);
            battery.Estimate="Estimating…";
            if (battery.Charging)
            {
                if (battery.Level==100) battery.Estimate="Fully charged";
                else if (rate>0)
                {
                    int minutes=Math.Max(5,(int)Math.Round((100-battery.Level)/rate/300)*5);
                    battery.Estimate="~"+(minutes/60>0 ? minutes/60+" h " : "")+minutes%60+" min to full";
                }
            }
            else
            {
                if(rate>0) {
                    double learned=1/rate/3600;
                    sample.LearnedHoursPerPoint=sample.LearnedHoursPerPoint>0?sample.LearnedHoursPerPoint*.75+learned*.25:learned;
                }
                if (battery.Level==0) battery.Estimate="Charge now";
                else if (sample.LearnedHoursPerPoint>0)
                {
                    int hours=Math.Max(1,(int)Math.Round(battery.Level*sample.LearnedHoursPerPoint));
                    battery.Estimate=hours<24 ? "~"+hours+" h left" : "~"+hours/24+" d "+hours%24+" h left";
                }
            }
            History[battery.Name]=sample;
        }
        static double TrendRate(Sample sample,bool charging,double minimum)
        {
            var points=sample.Trend.ToList();
            if(points.Count<2)return 0;
            // Include the current plateau without storing every repeated percentage.
            if(sample.ActiveSeconds>points.Last().Seconds)points.Add(new TrendPoint{Seconds=sample.ActiveSeconds,Level=sample.Level});
            if(points.Last().Seconds-points[0].Seconds<minimum || Math.Abs(points.Last().Level-points[0].Level)<2)return 0;
            double x=points.Average(p=>p.Seconds),y=points.Average(p=>p.Level);
            double variance=points.Sum(p=>(p.Seconds-x)*(p.Seconds-x));
            double slope=variance>0?points.Sum(p=>(p.Seconds-x)*(p.Level-y))/variance:0;
            double rate=charging?slope:-slope;
            return rate>0 && !Double.IsInfinity(rate) && !Double.IsNaN(rate)?rate:0;
        }
    }
}
