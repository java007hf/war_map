using HeroStats = System.Tuple<float?,float?,float?,float?,int?,bool,bool>;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
class Overlay : Form {

 readonly System.Collections.Generic.List<Tuple<string,float,float,string,uint,HeroStats>> markers = new System.Collections.Generic.List<Tuple<string,float,float,string,uint,HeroStats>>();
 readonly Timer timer = new Timer();
 volatile Tuple<string,float,float,string,uint,HeroStats>[] displayedMarkers = new Tuple<string,float,float,string,uint,HeroStats>[0];
 readonly int[] layout;
 readonly System.Collections.Generic.HashSet<uint> trackedWards = new System.Collections.Generic.HashSet<uint>();
 const string ObserverWardCode = "o033";
 const string SentryWardCode = "o034";
 readonly System.Collections.Generic.HashSet<uint> trackedUnits = new System.Collections.Generic.HashSet<uint>();
 readonly System.Collections.Generic.HashSet<uint> trackedSignatures = new System.Collections.Generic.HashSet<uint>();
 int trackedProcess;
 long trackedSelection;
 DateTime nextDiscovery;
 readonly System.Collections.Generic.Dictionary<uint,Tuple<long,long>> statLocations=new System.Collections.Generic.Dictionary<uint,Tuple<long,long>>();
 System.Threading.Tasks.Task<System.Collections.Generic.Dictionary<uint,Tuple<long,long>>> statSearch;
 int statProcess;
 long statSelection;
 DateTime nextStatSearch;
 System.Threading.Tasks.Task<uint[]> discovery;
 int discoveryProcess;
 long discoverySelection;
 readonly System.Collections.Generic.List<Tuple<string,float,float,string,uint,HeroStats>> lastMarkers = new System.Collections.Generic.List<Tuple<string,float,float,string,uint,HeroStats>>();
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
   Invalidate();
  };
 }
 void RunLive() {
  using(var stop=new System.Threading.ManualResetEvent(false)){
   var sampler=new System.Threading.Thread(delegate() {
    var clock=new Stopwatch();
    do {
     clock.Restart();
     RefreshMarkers(false);
     displayedMarkers=markers.ToArray();
    } while(!stop.WaitOne(Math.Max(0,50-(int)clock.ElapsedMilliseconds)));
   });
   sampler.IsBackground=true;
   sampler.Name="War3 position sampler";
   sampler.Start();
   try {
    timer.Start();
    Application.Run(this);
   } finally {
    timer.Stop();
    stop.Set();
    sampler.Join();
   }
  }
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
  foreach(var marker in displayedMarkers) {
   if(marker.Item6.Item6 || marker.Item6.Item7) continue;
   float x=layout[0]-Left+(marker.Item2-layout[4])*layout[2]/(layout[6]-layout[4]);
   float y=layout[1]-Top+(layout[7]-marker.Item3)*layout[3]/(layout[7]-layout[5]);
   if(x<layout[0]-Left || x>layout[0]-Left+layout[2] || y<layout[1]-Top || y>layout[1]-Top+layout[3])continue;
   if(marker.Item1==ObserverWardCode){
    e.Graphics.FillEllipse(Brushes.GreenYellow,x-2,y-2,4,4);
    continue;
   }
   if(marker.Item1==SentryWardCode){
    e.Graphics.DrawEllipse(Pens.DeepSkyBlue,x-5,y-5,10,10);
    continue;
   }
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
   trackedWards.Clear();
    trackedSignatures.Clear();
    statLocations.Clear();
    nextStatSearch=DateTime.MinValue;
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
 const int UnitFlagsOffset = 0x5C;
 const uint UnitDeadFlag = 0x08;
 const uint WardActiveFlag = 0x01000000;
 const uint UnitIllusionFlag = 0x40000000;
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
  byte[] code = Read(unit + 0x30, 4);
  Array.Reverse(code);
  foreach (byte c in code) if (!Char.IsLetterOrDigit((char)c) || c > 127) return false;
  string unitCode=System.Text.Encoding.ASCII.GetString(code);
  bool ward=unitCode==ObserverWardCode || unitCode==SentryWardCode;
  if(ward){
   uint flags=U((long)unit+UnitFlagsOffset);
   if(owner>=12 || (flags&(WardActiveFlag|UnitDeadFlag))!=WardActiveFlag) return false;
  } else if(U((long)unit+HeroAttributesOffset)<0x10000){
   return false;
  }
  byte[] position = Read(unit + PositionOffset, 8);
  float x = BitConverter.ToSingle(position, 0), y = BitConverter.ToSingle(position, 4);
  if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return false;
  var stats=ward ? new HeroStats(null,null,null,null,null,false,false) : GetStats(unit);
  markers.Add(Tuple.Create(unitCode,x,y,relation,owner,stats));
  if(ward) trackedWards.Add(unit);
  else trackedWards.Remove(unit);
  trackedUnits.Add(unit);
  if(recordObjects && ward) objectReport.Add(String.Format("Ward {0} slot={1} X={2:F2} Y={3:F2}",unitCode,owner,x,y));
  if(recordObjects && !ward) objectReport.Add(String.Format("{0} address=0x{1:X8} owner={2} local={3}",markers[markers.Count-1].Item1,unit,owner,localSlot));
  return true;
 }
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 [ThreadStatic] static IntPtr h;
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
                          System.Collections.Generic.HashSet<uint> seen,Action<uint> visit) {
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
     visit(unit);
    }
   }
  }

 }
 void PollDiscovery(int processId,long selection,System.Collections.Generic.HashSet<uint> signatures,
                    System.Collections.Generic.HashSet<uint> seen,uint player) {
  if(discovery!=null && discovery.IsCompleted){
   if(discovery.IsFaulted){
    Debug.WriteLine(discovery.Exception);
   } else if(discoveryProcess==processId && discoverySelection==selection){
    foreach(uint unit in discovery.Result){
     if(!seen.Add(unit)) continue;
     try {
      if(signatures.Contains(U(unit))) AddHero(unit,player);
     } catch(Exception) { }
    }
   }
   discovery=null;
  }
  if(discovery!=null || DateTime.UtcNow<nextDiscovery) return;

  discoveryProcess=processId;
  discoverySelection=selection;
  nextDiscovery=DateTime.UtcNow.AddSeconds(3);
  var searchSignatures=new System.Collections.Generic.HashSet<uint>(signatures);
  var excludedUnits=new System.Collections.Generic.HashSet<uint>(seen);
  discovery=System.Threading.Tasks.Task.Factory.StartNew(delegate {
   var found=new System.Collections.Generic.List<uint>();
   h=OpenProcess(0x410,false,processId);
   if(h==IntPtr.Zero) return found.ToArray();
   try {
    CheckPrivateRegions(searchSignatures,excludedUnits,found.Add);
   } finally {
    CloseHandle(h);
    h=IntPtr.Zero;
   }
   return found.ToArray();
  },System.Threading.CancellationToken.None,System.Threading.Tasks.TaskCreationOptions.None,System.Threading.Tasks.TaskScheduler.Default);
 }
 static Tuple<uint,uint,uint,uint> GetStatKey(uint unit){
  byte[] data=Read((long)unit+0xA0,0x28);
  return Tuple.Create(BitConverter.ToUInt32(data,0),BitConverter.ToUInt32(data,4),
                      BitConverter.ToUInt32(data,0x20),BitConverter.ToUInt32(data,0x24));
 }
 HeroStats GetStats(uint unit){
  uint flags=U((long)unit+UnitFlagsOffset);
  bool dead=(flags&UnitDeadFlag)!=0;
  bool illusion=(flags&UnitIllusionFlag)!=0;
  var statusOnly=new HeroStats(null,null,null,null,null,dead,illusion);
  Tuple<long,long> addresses;
  if(!statLocations.TryGetValue(unit,out addresses)) return statusOnly;
  try {
   var key=GetStatKey(unit);
   byte[] life=Read(addresses.Item1,0x74), magic=Read(addresses.Item2,0x74);
   if(BitConverter.ToUInt32(life,0)!=key.Item1 || BitConverter.ToUInt32(life,4)!=key.Item2 ||
      BitConverter.ToUInt32(magic,0)!=key.Item3 || BitConverter.ToUInt32(magic,4)!=key.Item4){
    statLocations.Remove(unit);
    return statusOnly;
   }
   float hp=BitConverter.ToSingle(life,0x64), maxHp=BitConverter.ToSingle(life,0x70);
   float mana=BitConverter.ToSingle(magic,0x64), maxMana=BitConverter.ToSingle(magic,0x70);
   if(!(hp>=0 && maxHp>0 && hp<=maxHp+1 && mana>=0 && maxMana>=0 && mana<=maxMana+1)) return statusOnly;
   return new HeroStats(hp,maxHp,mana,maxMana,null,dead,illusion);
  } catch(Exception) { statLocations.Remove(unit); return statusOnly; }
 }
 System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint> GetStatKeys(){
  var keys=new System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint>();
  foreach(uint unit in trackedUnits){
   if(trackedWards.Contains(unit)) continue;
   try { keys[GetStatKey(unit)]=unit; } catch(Exception) { }
  }
  return keys;
 }
 static System.Collections.Generic.Dictionary<uint,Tuple<long,long>> FindStats(int processId,
   System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint> keys){
  var found=new System.Collections.Generic.Dictionary<uint,Tuple<long,long>>();
  var components=new System.Collections.Generic.Dictionary<Tuple<uint,uint>,long>();
  foreach(var key in keys.Keys){
   components[Tuple.Create(key.Item1,key.Item2)]=0;
   components[Tuple.Create(key.Item3,key.Item4)]=0;
  }
  var firstIds=new System.Collections.Generic.HashSet<uint>(components.Keys.Select(key=>key.Item1));
  IntPtr process=OpenProcess(0x410,false,processId);
  if(process==IntPtr.Zero) return found;
  try {
   var buffer=new byte[65536];
   var regionSize=(UIntPtr)Marshal.SizeOf(typeof(MemoryRegion));
   for(long address=0x10000;address<int.MaxValue;){
    MemoryRegion region;
    if(VirtualQueryEx(process,new IntPtr(address),out region,regionSize)==UIntPtr.Zero) break;
    long end=(long)region.Base+region.Size;
    if(end<=address) break;
    address=end;
    if(region.State!=0x1000 || region.Type!=0x20000 || (region.Protect&0x100)!=0) continue;
    uint protect=region.Protect&255;
    if(protect!=2 && protect!=4 && protect!=8 && protect!=0x20 && protect!=0x40 && protect!=0x80) continue;
    const int recordSize=0x78;
    for(long start=region.Base;start<end;start+=buffer.Length-recordSize){
     UIntPtr got;
     if(!ReadProcessMemory(process,new IntPtr(start),buffer,(UIntPtr)Math.Min(buffer.Length,end-start),out got)) continue;
     int size=(int)got.ToUInt32();
     for(int i=0;i+recordSize<=size;i+=4){
      uint first=BitConverter.ToUInt32(buffer,i);
      if(!firstIds.Contains(first)) continue;
      var key=Tuple.Create(first,BitConverter.ToUInt32(buffer,i+4));
      if(!components.ContainsKey(key)) continue;
      uint unit;
      if(i+0x100<=size && keys.TryGetValue(Tuple.Create(first,key.Item2,
          BitConverter.ToUInt32(buffer,i+0x8C),BitConverter.ToUInt32(buffer,i+0x90)),out unit)){
       float lifeCap=BitConverter.ToSingle(buffer,i+0x70), manaCap=BitConverter.ToSingle(buffer,i+0xFC);
       if(lifeCap>0 && lifeCap<1000000 && manaCap>=0 && manaCap<1000000)
        found[unit]=Tuple.Create(start+i,start+i+0x8C);
      }
      float maximum=BitConverter.ToSingle(buffer,i+0x70);
      if(maximum>=0 && maximum<1000000 && BitConverter.ToUInt32(buffer,i+0x74)==start+i+0x100)
       components[key]=start+i;
     }
    }
   }
  } finally { CloseHandle(process); }
  foreach(var entry in keys){
   var key=entry.Key;
   long life=components[Tuple.Create(key.Item1,key.Item2)];
   long magic=components[Tuple.Create(key.Item3,key.Item4)];
   if(!found.ContainsKey(entry.Value) && life!=0 && magic!=0) found[entry.Value]=Tuple.Create(life,magic);
  }
  return found;
 }
 void PollStats(int processId,long selection){
  if(statSearch!=null && statSearch.IsCompleted){
   if(statSearch.IsFaulted) Debug.WriteLine(statSearch.Exception);
   else if(statProcess==processId && statSelection==selection){
    foreach(var entry in statSearch.Result) statLocations[entry.Key]=entry.Value;
   }
   statSearch=null;
  }
  if(statSearch!=null || DateTime.UtcNow<nextStatSearch || trackedUnits.All(unit=>trackedWards.Contains(unit) || statLocations.ContainsKey(unit))) return;
  var keys=GetStatKeys();
  if(keys.Count==0) return;
  statProcess=processId;
  statSelection=selection;
  nextStatSearch=DateTime.UtcNow.AddSeconds(10);
  statSearch=System.Threading.Tasks.Task.Factory.StartNew(()=>FindStats(processId,keys));
 }
 void AppendStatsReport(){
  if(trackedUnits.Count==0) return;
  var keys=GetStatKeysForReport();
  foreach(var entry in FindStats(trackedProcess,keys)) statLocations[entry.Key]=entry.Value;
  IntPtr process=OpenProcess(0x410,false,trackedProcess);
  if(process==IntPtr.Zero) return;
  h=process;
  try {
   foreach(uint unit in trackedUnits.Where(unit=>!trackedWards.Contains(unit)).OrderBy(unit=>U((long)unit+OwnerSlotOffset))){
    var stats=GetStats(unit);
    uint owner=U((long)unit+OwnerSlotOffset);
    string code=System.Text.Encoding.ASCII.GetString(Read((long)unit+0x30,4).Reverse().ToArray());
    objectReport.Add(String.Format("State slot={0} {1}: {2}, {3}, address=0x{4:X8}",owner,code,stats.Item6 ? "Dead" : "Alive",stats.Item7 ? "Illusion" : "Real",unit));
    objectReport.Add(!stats.Item1.HasValue ? String.Format("Stats slot={0} {1}: unmatched",owner,code) :
     String.Format("Stats slot={0} {1}: HP {2:F2}/{3:F2}, MP {4:F2}/{5:F2}",owner,code,stats.Item1,stats.Item2,stats.Item3,stats.Item4));
   }
  } finally { CloseHandle(process); h=IntPtr.Zero; }
 }
 System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint> GetStatKeysForReport(){
  IntPtr process=OpenProcess(0x410,false,trackedProcess);
  if(process==IntPtr.Zero) return new System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint>();
  h=process;
  try { return GetStatKeys(); }
  finally { CloseHandle(process); h=IntPtr.Zero; }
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
   statLocations.Clear();
   nextStatSearch=DateTime.MinValue;
   trackedUnits.Clear();
   trackedWards.Clear();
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
    trackedWards.Remove(unit);
   }
   PollDiscovery(game.Id,selection,signatures,seen,(uint)player);
   PollStats(game.Id,selection);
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
  if(check){
   int initial=markers.Count;
   CheckPrivateRegions(signatures,seen,delegate(uint unit){
    try { AddHero(unit,(uint)player); } catch(Exception) { }
   });
   scanReport+=Environment.NewLine+"Additional private-memory candidates: "+(markers.Count-initial);
  }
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
     overlay.AppendStatsReport();
     File.WriteAllText(Path.Combine(directory,"War3FriendlyOverlay-scan.txt"),(overlay.scanReport ?? "No active selection state.")+Environment.NewLine+String.Join(Environment.NewLine,overlay.objectReport.ToArray()));
     using(var log=File.CreateText(Path.Combine(directory,"War3FriendlyOverlay-check.txt")))
      foreach(var marker in overlay.markers)log.WriteLine("{0} {1:F3} {2:F3} {3}",marker.Item1,marker.Item2,marker.Item3,marker.Item4);
     return;
    }

    using(var tray=new NotifyIcon()){
     tray.Icon=SystemIcons.Application;
     tray.Text="War3 Friendly Overlay";
     tray.ContextMenuStrip=new ContextMenuStrip();
     tray.ContextMenuStrip.Items.Add("Exit",null,delegate {overlay.Close();});
     tray.Visible=true;

     overlay.RunLive();
    }
   }
  } catch(Exception e){MessageBox.Show(e.Message,"War3 Friendly Overlay");}
 }
}
