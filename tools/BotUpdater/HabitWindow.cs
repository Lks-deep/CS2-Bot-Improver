using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class HabitWindow : Form
    {
        private readonly string folder, settingsPath;
        private readonly ComboBox clips = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox record = new CheckBox { Text = "自动录制本机房主" }, apply = new CheckBox { Text = "人机学习我的路线和准心" };
        private readonly TrackBar timeline = new TrackBar { TickStyle = TickStyle.None };
        private readonly Panel plot = new StudioCard();
        private readonly Label detail = StudioTheme.Label("",10);
        private readonly Label[] keys = new Label[8];
        private static readonly int[] masks = {8,512,16,1024,4,2,65536,1};
        private readonly Timer timer = new Timer { Interval = 30 };
        private readonly List<int> stops = new List<int>();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Button play = StudioTheme.Button("播放");
        private readonly List<Frame> frames = new List<Frame>();
        private int initial;

        private sealed class Frame
        {
            public float Time,X,Y,Pitch,Yaw,Speed,DX,DY,MouseX,MouseY;
            public int Gun;
            public ulong Buttons;
            public bool Mouse;
        }

        public HabitWindow(string game)
        {
            settingsPath = Path.Combine(game, StudioSettings.PathInGame);
            folder = Path.Combine(Path.GetDirectoryName(settingsPath), "habits");
            Text = "操作学习与键位回放"; Font = StudioTheme.Type(10); BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text; ClientSize = new Size(820,582); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; StartPosition = FormStartPosition.CenterParent;
            var saved = StudioSettings.Load(settingsPath);
            record.Checked = saved.RecordHabits; apply.Checked = saved.ApplyHabits;
            StudioTheme.Put(this,record,20,12,190,32); StudioTheme.Put(this,apply,218,12,225,32);
            AddButton("保存开关",460,12,110,delegate {
                if (!File.Exists(Path.Combine(game,"gameinfo.gi"))) { MessageBox.Show(this,"请先在主界面选择 CS2 游戏目录。"); return; }
                try {
                    var value = StudioSettings.Load(settingsPath);
                    value.RecordHabits = record.Checked; value.ApplyHabits = apply.Checked;
                    StudioSettings.SaveFile(settingsPath,StudioSettings.Serialize(value));
                    detail.Text = "已保存，下回合载入。";
                } catch(Exception ex) { MessageBox.Show(this,ex.Message); }
            });
            AddButton("复制学习状态指令",635,12,162,delegate { CopyCommand("css_habit"); });
            StudioTheme.Put(this,clips,20,65,482,32); AddButton("刷新片段",514,62,110,Reload);
            AddButton("复制 BOT 复刻指令",635,62,162,CopyPlayback);
            AddButton("复制停止指令",635,514,162,StopCommand);
            StudioTheme.Put(this,StudioTheme.Label("普通对局会自动模仿。复制学习状态指令到游戏控制台可查看实际 BOT、帧数和偏差。",9),20,514,609,34);
            string[] names = {"W","A","S","D","蹲","跳","静步","开火"};
            AddButton("下一个急停",635,115,161,delegate {
                int at=stops.FindIndex(i=>i>timeline.Value);
                if(stops.Count==0){ detail.Text="本段没有检测到横移急停。"; return; }
                Pause(); timeline.Value=stops[at<0?0:at]; Display();
            });
            for (int i=0; i<keys.Length; i++) {
                keys[i] = StudioTheme.Label(names[i], 11, true);
                keys[i].TextAlign = ContentAlignment.MiddleCenter;
                StudioTheme.Put(this,keys[i],20+i*68,115,59,34);
            }
            StudioTheme.Put(this,plot,20,166,778,221); plot.Paint += Draw;
            StudioTheme.Put(this,timeline,20,397,778,38);
            StudioTheme.Put(this,play,20,444,90,35); play.Click += delegate {
                if(timer.Enabled){ Pause(); return; }
                if(frames.Count<2)return;
                if(timeline.Value == timeline.Maximum) timeline.Value=0;
                initial=timeline.Value; clock.Restart(); timer.Start(); play.Text="暂停";
            };
            StudioTheme.Put(this,detail,125,437,680,58);
            timeline.Scroll += delegate { Pause(); Display(); };
            timer.Tick += delegate {
                if(frames.Count==0){Pause();return;}
                double time = frames[initial].Time + clock.Elapsed.TotalSeconds;
                int i=timeline.Value;
                while(i<frames.Count-1 && frames[i+1].Time<=time)i++;
                timeline.Value=i; Display(); if(i==frames.Count-1) Pause();
            };
            clips.SelectedIndexChanged += delegate { ReadClip(); };
            FormClosed += delegate { timer.Dispose(); };
            Reload();
        }
        private void CopyPlayback()
        {
            string name = clips.SelectedItem as string;
            if (name == null || !File.Exists(Path.Combine(folder,name + ".br")))
            {
                detail.Text = "需要同名的 .br 原始录制。请打开自动录制，打完一段路线再刷新。";
                return;
            }
            if (name.Any(c => !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-')))
            {
                detail.Text = "录制文件名只能含英文字母、数字、横线和下划线。";
                return;
            }
            CopyCommand("css_habit_replay " + name);
        }

        private void StopCommand() { CopyCommand("css_habit_replay stop"); }

        private void CopyCommand(string command)
        {
            try
            {
                Pause();
                Clipboard.SetText(command);
                detail.Text = (command=="css_habit" ? "已复制。对局中粘贴到控制台，查看正在模仿和最近开局结果。\n" :
                    "已复制。正式回合阵亡后粘贴，看聊天里点名的 BOT。\n") + command;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                detail.Text = "剪贴板暂时忙，请再点一次。";
            }
        }

        private void AddButton(string title,int x,int y,int width,Action action)
        {
            var b=StudioTheme.Button(title); StudioTheme.Put(this,b,x,y,width,34); b.Click+=delegate {action();};
        }
        private void Reload()
        {
            string previous = clips.SelectedItem as string;
            clips.Items.Clear();
            if(Directory.Exists(folder)) clips.Items.AddRange(Directory.GetFiles(folder,"*.csv")
                .Select(Path.GetFileNameWithoutExtension).OrderByDescending(n=>n).ToArray());
            if(clips.Items.Count>0) clips.SelectedIndex = previous!=null && clips.Items.Contains(previous)?clips.Items.IndexOf(previous):0;
            else ReadClip();
        }
        private void Pause(){ timer.Stop(); clock.Reset(); play.Text="播放"; }
        private static float Number(string[] row,int index) { return float.Parse(row[index],CultureInfo.InvariantCulture); }
        private void ReadClip()
        {
            Pause(); frames.Clear(); stops.Clear(); timeline.Value=0; float mx=0,my=0;
            try {
                if(clips.SelectedItem!=null) foreach(var line in File.ReadLines(Path.Combine(folder,clips.SelectedItem+".csv")).Skip(1).Take(4096)){
                    var a=line.Split(','); bool mouse=a[10]=="1";
                    float dx=Number(a,8),dy=Number(a,9);
                    if(mouse){mx+=dx;my+=dy;}
                    frames.Add(new Frame {Time=Number(a,0),X=Number(a,1),Y=Number(a,2),Pitch=Number(a,4),Yaw=Number(a,5),
                        Speed=Number(a,6),Buttons=ulong.Parse(a[7],CultureInfo.InvariantCulture),DX=dx,DY=dy,MouseX=mx,MouseY=my,
                        Mouse=mouse,Gun=(int)Number(a,11)});
                }
            } catch(Exception ex){frames.Clear();MessageBox.Show(this,ex.Message,"读取录制");}
            for(int i=1; i<frames.Count; i++)
            {
                if(frames[i].Speed>48 || frames[i-1].Speed<=48)continue;
                for(int j=i-1; j>=0 && frames[i].Time-frames[j].Time<=0.22f; j--)
                    if(frames[j].Speed>100 && (frames[j].Buttons & (512UL|1024UL))!=0)
                    { stops.Add(i); break; }
            }
            timeline.Maximum=Math.Max(0,frames.Count-1); Display();
        }
        private void Display()
        {
            Frame f=frames.Count==0?null:frames[timeline.Value];
            for(int i=0;i<keys.Length;i++){
                bool held=f!=null && (f.Buttons & (ulong)masks[i])!=0;
                keys[i].BackColor=held?StudioTheme.Accent:StudioTheme.Control;
                keys[i].ForeColor=held?StudioTheme.Canvas:StudioTheme.Text;
            }
            detail.Text=f==null?"开启录制后打一个本地回合，点击刷新片段。":
                string.Format("{0:F2} 秒    移速 {1:F0} u/s    武器 #{2}    俯仰 {3:F1}°    朝向 {4:F1}°\n鼠标增量 {5}",
                f.Time,f.Speed,f.Gun,f.Pitch,f.Yaw,f.Mouse?string.Format("({0}, {1})",f.DX,f.DY):"本帧未提供");
            plot.Invalidate();
        }
        private void Draw(object sender,PaintEventArgs ev)
        {
            Graphics g=ev.Graphics;
            using(var ink=new SolidBrush(StudioTheme.Text)) {
                g.DrawString("走位与准心朝向",Font,ink,12,8); g.DrawString("鼠标相对轨迹 · 最近 1 秒",Font,ink,404,8);
            }
            if(frames.Count==0)return;
            int end=timeline.Value,start=end;
            while(start>0 && frames[end].Time-frames[start-1].Time<=1)start--;
            DrawTrail(g,start,end,false); DrawTrail(g,start,end,true);
        }
        private void DrawTrail(Graphics g,int start,int end,bool mouse)
        {
            Frame current=frames[end];
            var points=new List<PointF>();float extent=1;
            for(int i=start;i<=end;i++){
                var f=frames[i];
                float x=mouse?f.MouseX-current.MouseX:f.X-current.X;
                float y=mouse?f.MouseY-current.MouseY:current.Y-f.Y;
                points.Add(new PointF(x,y));extent=Math.Max(extent,Math.Max(Math.Abs(x),Math.Abs(y)));
            }
            float scale=Math.Min(mouse?2f:1f,78f/extent);
            int cx=mouse?581:188,cy=124;
            var scaled=points.Select(p=>new PointF(cx+p.X*scale,cy+p.Y*scale)).ToArray();
            using(var pen=new Pen(StudioTheme.Accent,2)){
                if(scaled.Length>1)g.DrawLines(pen,scaled);
                g.DrawEllipse(pen,cx-3,cy-3,6,6);
                if(!mouse){
                    double yaw=current.Yaw*Math.PI/180;
                    pen.Color=StudioTheme.Alert;
                    g.DrawLine(pen,cx,cy,cx+(float)Math.Cos(yaw)*25,cy-(float)Math.Sin(yaw)*25);
                }
            }
        }
    }
}
