using System.Windows.Forms;
using System.Drawing;
using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
class Overlay : Form {

 readonly System.Collections.Generic.List<Tuple<string,float,float,string>> markers = new System.Collections.Generic.List<Tuple<string,float,float,string>>();
 readonly Timer timer = new Timer();
 readonly int[] layout;
 public Overlay(int[] layout) {
  this.layout=layout;
  FormBorderStyle=FormBorderStyle.None;
  BackColor=Color.Magenta;
  TransparencyKey=BackColor;
  TopMost=true;
  ShowInTaskbar=false;
  StartPosition=FormStartPosition.Manual;
  Bounds=SystemInformation.VirtualScreen;
  DoubleBuffered=true;
  timer.Interval=250;
  timer.Tick+=delegate { RefreshMarkers(false); Invalidate(); };
  timer.Start();
 }
 protected override bool ShowWithoutActivation { get {return true;} }
 protected override CreateParams CreateParams {
  get { var p=base.CreateParams; p.ExStyle|=0x08000000|0x20|0x80; return p; }
 }
 protected override void OnPaint(PaintEventArgs e) {
  base.OnPaint(e);
  float mapLeft = layout[0] - Left;
  float mapTop = layout[1] - Top;
  e.Graphics.DrawRectangle(Pens.Cyan, mapLeft, mapTop, layout[2], layout[3]);
  foreach(var marker in markers) {
   float x=layout[0]-Left+(marker.Item2-layout[4])*layout[2]/(layout[6]-layout[4]);
   float y=layout[1]-Top+(layout[7]-marker.Item3)*layout[3]/(layout[7]-layout[5]);
   if(x<layout[0]-Left || x>layout[0]-Left+layout[2] || y<layout[1]-Top || y>layout[1]-Top+layout[3])continue;
   e.Graphics.FillEllipse(Brushes.Lime,x-3,y-3,6,6);
   Color textColor;
   if (marker.Item4 == "Self")
   {
    textColor = Color.Yellow;
   }
   else if (marker.Item4 == "Friendly")
   {
    textColor = Color.Lime;
   } else
   {
    textColor = Color.Red;
   }
   TextRenderer.DrawText(e.Graphics,marker.Item1,Font,new Point((int)x+4,(int)y-8),textColor,Color.Black);
  }
 }
 void RefreshMarkers(bool check) {
  markers.Clear();
  foreach(var game in Process.GetProcessesByName("War3")) using(game) {

   IntPtr handle=OpenProcess(0x410,false,game.Id);
   if(handle==IntPtr.Zero){if(check)throw new System.ComponentModel.Win32Exception();continue;}
   h=handle;
   try { Scan(game); }
   catch { if(check)throw; markers.Clear(); }
   finally { CloseHandle(handle); }
   break;
  }
 }
 const int HeroAttributesOffset = 0x1F0;
 const int PositionOffset = 0x284;
 const int OwnerSlotOffset = 0x58;
 static int Team(uint slot) {
  if(slot <= 4) return 1;
  if(slot <= 9) return 2;
  return 0;
 }
 static string Relation(uint owner, uint localSlot) {
  if(owner == localSlot) return "Self";
  int ownerTeam = Team(owner), localTeam = Team(localSlot);
  if(ownerTeam == 0 || localTeam == 0) return "Unknown";
  return ownerTeam == localTeam ? "Friendly" : "Enemy";
 }
 bool AddHero(uint unit, uint localSlot) {
  uint owner=U(unit+OwnerSlotOffset);
  string relation=Relation(owner,localSlot);
  uint hero = U(unit + HeroAttributesOffset);
  if (hero < 0x10000) return false;
  byte[] code = Read(unit + 0x30, 4);
  Array.Reverse(code);
  foreach (byte c in code) if (!Char.IsLetterOrDigit((char)c) || c > 127) return false;
  byte[] position = Read(unit + PositionOffset, 8);
  float x = BitConverter.ToSingle(position, 0), y = BitConverter.ToSingle(position, 4);
  if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return false;
  markers.Add(Tuple.Create(System.Text.Encoding.ASCII.GetString(code),x,y,relation));
  return true;
 }
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 static IntPtr h;
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool ReadProcessMemory(IntPtr p,IntPtr a,byte[] b,UIntPtr n,out UIntPtr got);
 static byte[] Read(long a,int n) {
  byte[] b=new byte[n]; UIntPtr got;
  if(!ReadProcessMemory(h,new IntPtr(a),b,(UIntPtr)n,out got)||got.ToUInt64()!=(ulong)n) throw new Exception("Read failed at "+a.ToString("X")+" error "+Marshal.GetLastWin32Error());
  return b;
 }
 static uint U(long a) {return BitConverter.ToUInt32(Read(a,4),0);}
 void Scan(Process game) {
  long b=0;
  foreach(ProcessModule m in game.Modules) if(m.ModuleName.Equals("Game.dll",StringComparison.OrdinalIgnoreCase)) { if(m.FileVersionInfo.FileVersion != "1.27.0.52240") throw new Exception("Unsupported Game.dll version: "+m.FileVersionInfo.FileVersion); b=(uint)m.BaseAddress.ToInt32(); }
  if(b==0) throw new Exception("Game.dll absent");
  long selection=U(b+0xBE4238);
  if(selection==0)return;
  int player=BitConverter.ToUInt16(Read(selection+0x28,2),0);
  long list=U(U(selection+0x58+4*player)+0x34);
  uint count=U(list+0x1F8);

  if(count==0||count>24)return;
  long table=U(U(b+0xBE40A8)+12);
    long node=U(list+0x1F0);
  uint anchor=U(node+8);
  uint signature=U(anchor);
  var seen=new System.Collections.Generic.HashSet<uint>();
  var reported = new System.Collections.Generic.HashSet<uint>();

  // Current-match preview. Validate the selected object before using this temporary address.
  const long currentMatchWindow = 0x1C542870;
  try {
   if (U(currentMatchWindow + 14 * 4) == anchor) {
    byte[] entries = Read(currentMatchWindow, 33 * 4);
    for (int offset = 0; offset < entries.Length; offset += 4) {
     uint unit = BitConverter.ToUInt32(entries, offset);
     try {
      if (unit >= 0x10000 && seen.Add(unit) && U(unit) == signature && AddHero(unit, (uint)player))
       reported.Add(unit);
     } catch (Exception) { }
    }
    return;
   }
  } catch (Exception) { }

  for(int block=0;block<256;block++){
   byte[] raw;
   try{raw=Read(table+4096L*block,4096);}catch{continue;}
   for(int i=4;i<raw.Length;i+=8){
    uint p=BitConverter.ToUInt32(raw,i);

    if(p<0x10000||(p&3)!=0||!seen.Add(p))continue;
    try{
     if(U(p)!=signature)continue;
     if(AddHero(p,(uint)player))reported.Add(p);
    }catch{}
   }
  }
  for(int i=0;i<count && node!=0;i++){
   uint unit=U(node+8);
   if(unit!=0 && !reported.Contains(unit) && AddHero(unit,(uint)player))reported.Add(unit);
   node=U(node);
  }
 }
 [STAThread]
 static void Main(string[] args) {
  string directory=AppDomain.CurrentDomain.BaseDirectory;
  string settings=Path.Combine(directory,"War3FriendlyOverlay.ini");
  bool check=args.Length==1 && args[0]=="--check";
  try {
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
    Process.Start(new ProcessStartInfo(Application.ExecutablePath){Verb="runas",UseShellExecute=true});
    return;
   }
   string[] values=File.ReadAllText(settings).Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
   int[] layout=Array.ConvertAll(values,int.Parse);
   if(layout.Length!=8 || layout[2]<=0 || layout[3]<=0 || layout[6]<=layout[4] || layout[7]<=layout[5])
    throw new FormatException("Expected: left top width height minX minY maxX maxY.");
   Application.EnableVisualStyles();
   using(var overlay=new Overlay(layout)){
    if(check){
     overlay.RefreshMarkers(true);
     using(var log=File.CreateText(Path.Combine(directory,"War3FriendlyOverlay-check.txt")))
      foreach(var marker in overlay.markers)log.WriteLine("{0} {1:F3} {2:F3} {3}",marker.Item1,marker.Item2,marker.Item3,marker.Item4);
     return;
    }
    overlay.timer.Stop();
    using(var tray=new NotifyIcon()){
     tray.Icon=SystemIcons.Application;
     tray.Text="War3 Friendly Overlay";
     tray.ContextMenuStrip=new ContextMenuStrip();
     tray.ContextMenuStrip.Items.Add("Exit",null,delegate {overlay.Close();});
     tray.Visible=true;
     overlay.timer.Start();
     Application.Run(overlay);
    }
   }
  } catch(Exception e){MessageBox.Show(e.Message,"War3 Friendly Overlay");}
 }
}
