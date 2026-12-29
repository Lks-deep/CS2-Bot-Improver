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
    internal sealed class HabitWindow : Panel
    {
        private readonly string folder, settingsPath;
        private readonly ComboBox clips = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox record = new CheckBox { Text = "自动录制我的游戏操作" }, apply = new CheckBox { Text = "允许人机学习录制内容" };
        private readonly CheckBox freeze = new CheckBox { Text = "录制并复刻我的准备动作" };
        private readonly TrackBar timeline = new TrackBar { TickStyle = TickStyle.None };
        private readonly Panel plot = new StudioCard();
        private readonly Label detail = StudioTheme.Label("",10);
        private readonly Label libraryNotice = StudioTheme.Help("完成本地对局后点击刷新，选择片段查看录制内容。");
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
            Font = StudioTheme.Type(10); BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            var stack = new StudioStack();
            Controls.Add(stack);
            var settings = stack.AddSection("录制与学习", "自动录制每张地图最多保存 48 段。保留已有录制，也可以在游戏内单独录一段。", 144);
            var saved = StudioSettings.Load(settingsPath);
            record.Checked = saved.RecordHabits; apply.Checked = saved.ApplyHabits; freeze.Checked = saved.FreezeHabits;
            StudioTheme.Put(settings,record,18,68,220,30); StudioTheme.Put(settings,apply,249,68,231,30);
            StudioTheme.Put(settings,freeze,18,102,260,30);
            Button save = null;
            save = AddButton(settings,"保存开关",0,66,112,delegate {
                if (!File.Exists(Path.Combine(game,"gameinfo.gi"))) { MessageBox.Show(this,"请先在主界面选择 CS2 游戏目录。"); return; }
                try {
                    var value = StudioSettings.Load(settingsPath);
                    value.RecordHabits = record.Checked; value.ApplyHabits = apply.Checked; value.FreezeHabits = freeze.Checked;
                    StudioSettings.SaveFile(settingsPath,StudioSettings.Serialize(value));
                    detail.Text = "已保存，下回合载入。";
                    save.Text = "已保存";
                } catch(Exception ex) { MessageBox.Show(this,ex.Message); }
            },true);
            record.CheckedChanged += delegate { save.Text = "保存开关"; };
            apply.CheckedChanged += delegate { save.Text = "保存开关"; };
            freeze.CheckedChanged += delegate { save.Text = "保存开关"; };
            StudioTheme.Stretch(settings,w => save.Left = w - 130);
            var library = stack.AddSection("录制片段", "", 184);
            StudioTheme.Put(library,libraryNotice,18,45,350,21);
            StudioTheme.Put(library,clips,18,66,320,30);
            var refresh = AddButton(library,"刷新片段",0,64,104,Reload);
            AddButton(library,"复制 BOT 复刻指令",18,102,176,CopyPlayback,true);
            AddButton(library,"复制学习状态指令",204,102,176,delegate { CopyCommand("css_habit"); });
            AddButton(library,"复制停止指令",390,102,136,StopCommand);
            AddButton(library,"复制单段录制指令",18,140,176,delegate { CopyCommand("css_habit once"); });
            StudioTheme.Stretch(library,w => { refresh.Left = w-122; clips.Width = w-152; libraryNotice.Width = w-36; });

            var viewer = stack.AddSection("操作轨迹", "", 357);
            string[] names = {"W","A","S","D","蹲","跳","静步","开火"};
            var nextStop = AddButton(viewer,"下一个急停",0,45,136,delegate {
                int at=stops.FindIndex(i=>i>timeline.Value);
                if(stops.Count==0){ detail.Text="本段没有检测到横移急停。"; return; }
                Pause(); timeline.Value=stops[at<0?0:at]; Display();
            });
            for (int i=0; i<keys.Length; i++) {
                keys[i] = StudioTheme.Label(names[i], 11, true);
                keys[i].TextAlign = ContentAlignment.MiddleCenter;
                StudioTheme.Put(viewer,keys[i],18+i*54,45,47,32);
            }
            plot.BackColor = StudioTheme.Canvas;
            StudioTheme.Put(viewer,plot,18,85,480,170); plot.Paint += Draw;
            StudioTheme.Put(viewer,timeline,18,261,480,32);
            StudioTheme.Put(viewer,play,18,299,90,30); play.Click += delegate {
                if(timer.Enabled){ Pause(); return; }
                if(frames.Count<2)return;
                if(timeline.Value == timeline.Maximum) timeline.Value=0;
                initial=timeline.Value; clock.Restart(); timer.Start(); play.Text="暂停";
            };
            stack.AddSection("在游戏中验证复刻", "自动复刻出生路线需要在「战术与身法」选择「模仿玩家路线」。用学习状态指令查看本回合匹配人数和实跑帧数。", 100);
            detail.AutoEllipsis = false;
            detail.TextAlign = ContentAlignment.TopLeft;
            StudioTheme.Put(viewer,detail,120,296,320,58);
            StudioTheme.Stretch(viewer,w => {
                nextStop.Left = w - 154;
                plot.Width = timeline.Width = w - 36;
                detail.Width = w - 138;
                plot.Invalidate();
            });
            timeline.Scroll += delegate { Pause(); Display(); };
            timer.Tick += delegate {
                if(frames.Count==0){Pause();return;}
                double time = frames[initial].Time + clock.Elapsed.TotalSeconds;
                int i=timeline.Value;
                while(i<frames.Count-1 && frames[i+1].Time<=time)i++;
                timeline.Value=i; Display(); if(i==frames.Count-1) Pause();
            };
            clips.SelectedIndexChanged += delegate { ReadClip(); };
            Reload();
        }
        private void CopyPlayback()
        {
            string name = clips.SelectedItem as string;
            if (name == null || !File.Exists(Path.Combine(folder,name + ".br")))
            {
                detail.Text = "需要同名的 .br 原始录制。请打开自动录制，打完一段路线再刷新。";
                libraryNotice.Text = "找不到原始录制，请打开自动录制并打完一段路线。";
                return;
            }
            if (name.Any(c => !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-')))
            {
                detail.Text = "录制文件名只能含英文字母、数字、横线和下划线。";
                libraryNotice.Text = detail.Text;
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
                libraryNotice.Text = "已复制指令，请粘贴到游戏控制台。";
                string guidance = command=="css_habit" ? "对局中粘贴到控制台，查看匹配人数、实跑帧数和最近结果。" :
                    command=="css_habit once" ? "粘贴到控制台后录当前或下一段存活的正式回合，录一段后停止。" :
                    command=="css_habit_replay stop" ? "粘贴到控制台即可停止手动回放。" :
                    "正式回合阵亡后粘贴，看聊天里点名的 BOT。";
                detail.Text = guidance + "\n" + command;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                detail.Text = "剪贴板暂时忙，请再点一次。";
                libraryNotice.Text = detail.Text;
            }
        }

        private Button AddButton(Control parent,string title,int x,int y,int width,Action action,bool primary=false)
        {
            var b=StudioTheme.Button(title,primary); StudioTheme.Put(parent,b,x,y,width,34); b.Click+=delegate {action();};
            return b;
        }
        private void Reload()
        {
            string previous = clips.SelectedItem as string;
            clips.Items.Clear();
            if(Directory.Exists(folder)) clips.Items.AddRange(Directory.GetFiles(folder,"*.csv")
                .Select(Path.GetFileNameWithoutExtension).OrderByDescending(n=>n).ToArray());
            if(clips.Items.Count>0) clips.SelectedIndex = previous!=null && clips.Items.Contains(previous)?clips.Items.IndexOf(previous):0;
            else ReadClip();
            libraryNotice.Text = clips.Items.Count == 0 ? "暂无录制。开启自动录制并完成本地对局。" : "已找到 " + clips.Items.Count + " 段录制，选择片段查看内容。";
        }
        internal void Pause(){ timer.Stop(); clock.Reset(); play.Text="播放"; }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { Pause(); timer.Dispose(); }
            base.Dispose(disposing);
        }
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
            int middle=plot.Width / 2;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var grid=new Pen(StudioTheme.Border))
            {
                g.DrawLine(grid,middle,0,middle,plot.Height);
                for (int col=0;col<2;col++)
                {
                    int x=col*middle;
                    for (int i=1;i<5;i++) g.DrawLine(grid,x+8,35+i*(plot.Height-45)/5,x+middle-8,35+i*(plot.Height-45)/5);
                    for (int i=1;i<5;i++) g.DrawLine(grid,x+i*middle/5,35,x+i*middle/5,plot.Height-10);
                }
            }
            using(var ink=new SolidBrush(StudioTheme.Text)) {
                g.DrawString("走位与准心朝向",Font,ink,12,8); g.DrawString("鼠标轨迹 · 最近 1 秒",Font,ink,middle+12,8);
            }
            if(frames.Count==0)
            {
                TextRenderer.DrawText(g,"等待录制片段",Font,new Rectangle(0,40,middle,plot.Height-40),StudioTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g,"暂无鼠标数据",Font,new Rectangle(middle,40,middle,plot.Height-40),StudioTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }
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
            float scale=Math.Min(mouse?2f:1f,Math.Min(plot.Width/4f-14, (plot.Height-43)/2f-8)/extent);
            int cx=mouse?plot.Width*3/4:plot.Width/4,cy=(plot.Height+35)/2;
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
