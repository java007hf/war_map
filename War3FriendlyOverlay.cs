using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
class Overlay : Form {

 readonly System.Collections.Generic.List<Tuple<string,float,float,string,uint>> markers = new System.Collections.Generic.List<Tuple<string,float,float,string,uint>>();
 readonly Timer timer = new Timer();
 readonly int[] layout;
 readonly System.Collections.Generic.HashSet<uint> trackedUnits = new System.Collections.Generic.HashSet<uint>();
 readonly System.Collections.Generic.HashSet<uint> trackedSignatures = new System.Collections.Generic.HashSet<uint>();
 int trackedProcess;
 long trackedSelection;
 DateTime nextDiscovery;
 readonly System.Collections.Generic.List<Tuple<string,float,float,string,uint>> lastMarkers = new System.Collections.Generic.List<Tuple<string,float,float,string,uint>>();
 DateTime lastMarkerUpdate;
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
  timer.Interval=50;
  timer.Tick+=delegate {
   KeepAboveWar3();
   RefreshMarkers(false);
   Invalidate();
  };
  timer.Start();
 }
 protected override bool ShowWithoutActivation { get {return true;} }
 static readonly IntPtr HwndTopMost = new IntPtr(-1);
 const uint SwpNoSize = 0x0001;
 const uint SwpNoMove = 0x0002;
 const uint SwpNoActivate = 0x0010;
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);

 void KeepAboveWar3() {
  if(!IsHandleCreated || !Visible) return;
  IntPtr foreground=GetForegroundWindow();
  if(foreground==IntPtr.Zero || foreground==Handle) return;

  uint processId;
  if(GetWindowThreadProcessId(foreground,out processId)==0) return;
  try {
   using(var process=Process.GetProcessById((int)processId)) {
    if(!IsWar3Process(process.ProcessName)) return;
   }
  } catch(ArgumentException) {
   return;
  } catch(InvalidOperationException) {
   return;
  }

  SetWindowPos(Handle,HwndTopMost,0,0,0,0,SwpNoSize|SwpNoMove|SwpNoActivate);
 }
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
   bool friendly=marker.Item4=="Self" || marker.Item4=="Friendly";
   if(friendly){
    e.Graphics.FillEllipse(Brushes.Lime,x-3,y-3,6,6);
   } else if(marker.Item4=="Enemy"){
    var labelBounds=new Rectangle((int)x-10,(int)y-7,20,14);
    TextRenderer.DrawText(e.Graphics,marker.Item5.ToString(),Font,labelBounds,Color.Red,
      TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
   }
  }
 }
 static bool IsWar3Process(string name) {
  return name.Equals("War3",StringComparison.OrdinalIgnoreCase) ||
         name.Equals("16_war3",StringComparison.OrdinalIgnoreCase);
 }
 void RefreshMarkers(bool check) {
  markers.Clear();
  bool gameFound=false;
  foreach(var game in Process.GetProcessesByName("War3").Concat(Process.GetProcessesByName("16_war3"))) using(game) {
   gameFound=true;
   if(trackedProcess!=game.Id){
    trackedProcess=game.Id;
    trackedSelection=0;
    trackedUnits.Clear();
    trackedSignatures.Clear();
    lastMarkers.Clear();
    nextDiscovery=DateTime.MinValue;
   }

   IntPtr handle=OpenProcess(0x410,false,game.Id);
   if(handle==IntPtr.Zero){if(check)throw new System.ComponentModel.Win32Exception();continue;}
   h=handle;
   try { Scan(game, check); }
   catch { if(check)throw; markers.Clear(); }
   finally { CloseHandle(handle); }
   break;
  }
  if(check) return;
  if(!gameFound){
   trackedProcess=0;
   lastMarkers.Clear();
   return;
  }
  DateTime now=DateTime.UtcNow;
  if(markers.Count>0){
   lastMarkers.Clear();
   lastMarkers.AddRange(markers);
   lastMarkerUpdate=now;
  } else if(now-lastMarkerUpdate<=TimeSpan.FromSeconds(2)){
   markers.AddRange(lastMarkers);
  }
 }
 const int HeroAttributesOffset = 0x1F0;
 const int PositionOffset = 0x284;
 const int OwnerSlotOffset = 0x58;
 static int Team(uint slot) {
  if(slot >= 1 && slot <= 5) return 1;
  if(slot >= 7 && slot <= 11) return 2;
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
  markers.Add(Tuple.Create(System.Text.Encoding.ASCII.GetString(code),x,y,relation,owner));
  trackedUnits.Add(unit);
  if(recordObjects) objectReport.Add(String.Format("{0} address=0x{1:X8} owner={2} local={3}",markers[markers.Count-1].Item1,unit,owner,localSlot));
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
 [StructLayout(LayoutKind.Sequential)]
 struct MemoryRegion {
  public uint Base, AllocationBase, AllocationProtect, Size, State, Protect, Type;
 }
 [DllImport("kernel32.dll")]
 static extern UIntPtr VirtualQueryEx(IntPtr process,IntPtr address,out MemoryRegion region,UIntPtr length);

 void CheckPrivateRegions(System.Collections.Generic.HashSet<uint> signatures,
                          System.Collections.Generic.HashSet<uint> seen,uint player) {
  int initial=markers.Count;
  var buffer=new byte[65536];
  var regionSize=(UIntPtr)Marshal.SizeOf(typeof(MemoryRegion));
  for(long address=0x10000;address<int.MaxValue;){
   MemoryRegion region;
   if(VirtualQueryEx(h,new IntPtr(address),out region,regionSize)==UIntPtr.Zero) break;
   long end=(long)region.Base+region.Size;
   if(end<=address) break;
   address=end;
   if(region.State!=0x1000 || region.Type!=0x20000 || (region.Protect&0x100)!=0) continue;
   if((region.Protect&0xff)!=4 && (region.Protect&0xff)!=8) continue;
   for(long chunk=region.Base;chunk<end;chunk+=buffer.Length){
    int size=(int)Math.Min(buffer.Length,end-chunk);
    UIntPtr got;
    if(!ReadProcessMemory(h,new IntPtr(chunk),buffer,(UIntPtr)size,out got)) continue;
    for(int offset=0;offset+4<=(int)got.ToUInt32();offset+=4){
     if(!signatures.Contains(BitConverter.ToUInt32(buffer,offset))) continue;
     uint unit=(uint)(chunk+offset);
     if(!seen.Add(unit)) continue;
     try { AddHero(unit,player); } catch(Exception) { }
    }
   }
  }
  if(scanReport!=null) scanReport+=Environment.NewLine+"Additional private-memory candidates: "+(markers.Count-initial);
 }
 string scanReport;
 readonly System.Collections.Generic.List<string> objectReport=new System.Collections.Generic.List<string>();
 bool recordObjects;
 void Scan(Process game, bool check) {
  recordObjects=check;
  objectReport.Clear();
  long b=0;
  foreach(ProcessModule m in game.Modules) if(m.ModuleName.Equals("Game.dll",StringComparison.OrdinalIgnoreCase)) { if(m.FileVersionInfo.FileVersion != "1.27.0.52240") throw new Exception("Unsupported Game.dll version: "+m.FileVersionInfo.FileVersion); b=(uint)m.BaseAddress.ToInt32(); }
  if(b==0) throw new Exception("Game.dll absent");
  long selection=U(b+0xBE4238);
  if(selection==0)return;
  if(trackedSelection!=selection){
   trackedSelection=selection;
   trackedUnits.Clear();
   lastMarkers.Clear();
   nextDiscovery=DateTime.MinValue;
  }
  int player=BitConverter.ToUInt16(Read(selection+0x28,2),0);
  if(player>=12) return;

  var signatures=trackedSignatures;
  var seen=new System.Collections.Generic.HashSet<uint>();
  for(int slot=0;slot<12;slot++){
   try {
    uint state=U(selection+0x58+4*slot);
    if(state<0x10000) continue;
    uint list=U((long)state+0x34);
    if(list<0x10000) continue;
    uint count=U((long)list+0x1F8);
    if(count==0||count>24) continue;
    uint node=U((long)list+0x1F0);
    for(int i=0;i<count && node>=0x10000;i++){
     uint unit=U((long)node+8);
     node=U(node);
     if(unit<0x10000 || !seen.Add(unit)) continue;
     try {
      signatures.Add(U(unit));
      AddHero(unit,(uint)player);
     } catch(Exception) { }
    }
   } catch(Exception) { }
  }
  int selectedHeroes=markers.Count;
  int readableBlocks=0, matchingObjects=0;
  var selectedUnits=check ? new System.Collections.Generic.HashSet<uint>(seen) : null;
  int[] knownEntries=new int[2], matchingEntries=new int[2];
  if(check) scanReport=String.Format("Selection objects: {0}, signatures: {1}, heroes: {2}",seen.Count,signatures.Count,selectedHeroes);
  if(signatures.Count==0) return;
  if(!check){
   foreach(uint unit in new System.Collections.Generic.List<uint>(trackedUnits)){
    if(!seen.Add(unit)) continue;
    try {
     if(signatures.Contains(U(unit)) && AddHero(unit,(uint)player)) continue;
    } catch(Exception) { }
    trackedUnits.Remove(unit);
   }
   if(DateTime.UtcNow>=nextDiscovery){
    CheckPrivateRegions(signatures,seen,(uint)player);
    nextDiscovery=DateTime.UtcNow.AddSeconds(3);
   }
   return;
  }

  uint table;
  try {
   uint tableState=U(b+0xBE40A8);
   if(tableState<0x10000) return;
   table=U((long)tableState+12);
  } catch(Exception) {
   return;
  }
  if(table<0x10000) return;

  for(int block=0;block<256;block++){
   byte[] raw;
   try { raw=Read(table+4096L*block,4096); }
   catch(Exception) { continue; }
   readableBlocks++;
   for(int i=check ? 0 : 4;i<raw.Length;i+=check ? 4 : 8){
    uint unit=BitConverter.ToUInt32(raw,i);
    if(unit<0x10000 || (unit&3)!=0) continue;
    int lane=(i&4)/4;
    if(check && selectedUnits.Contains(unit)) knownEntries[lane]++;
    if(!seen.Add(unit)) continue;
    try {
     if(!signatures.Contains(U(unit))) continue;
     matchingObjects++;
     if(check) matchingEntries[lane]++;
     AddHero(unit,(uint)player);
    } catch(Exception) { }
   }
  }
  if(check) scanReport+=Environment.NewLine+String.Format("Table blocks: {0}/256, matching objects: {1}, additional heroes: {2}",readableBlocks,matchingObjects,markers.Count-selectedHeroes);
  if(check) scanReport+=Environment.NewLine+String.Format("Offsets +0/+4: known selection {0}/{1}, new matches {2}/{3}",knownEntries[0],knownEntries[1],matchingEntries[0],matchingEntries[1]);
  if(check) CheckPrivateRegions(signatures,seen,(uint)player);
 }
 [STAThread]
 static void Main(string[] args) {
  string directory=AppDomain.CurrentDomain.BaseDirectory;
  string settings=Path.Combine(directory,"War3FriendlyOverlay.ini");
  bool check=args.Length==1 && args[0]=="--check";
  try {
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
    Process.Start(new ProcessStartInfo(Application.ExecutablePath){Verb="runas",Arguments=check ? "--check" : "",UseShellExecute=true});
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
     File.WriteAllText(Path.Combine(directory,"War3FriendlyOverlay-scan.txt"),(overlay.scanReport ?? "No active selection state.")+Environment.NewLine+String.Join(Environment.NewLine,overlay.objectReport.ToArray()));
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
