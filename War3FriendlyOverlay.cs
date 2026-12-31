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
 Tuple<string,float,float,string,uint,HeroStats>[] paintedMarkers;
 readonly System.Collections.Generic.Dictionary<string,Bitmap> heroIcons = new System.Collections.Generic.Dictionary<string,Bitmap>(StringComparer.Ordinal);
 const float LowEnemyHealth=300f;
 const uint BlinkHalfPeriodMs=350;
 readonly Stopwatch blinkClock=Stopwatch.StartNew();
 bool blinkVisible=true;
 readonly int[] layout;
 const int ReferenceWidth=1920, ReferenceHeight=1080;
 Rectangle mapBounds;
 Rectangle overlayBounds;
 IntPtr gameWindow;
 IntPtr borderlessWindow;
 uint windowedStyle;
 WindowPlacement windowedPlacement;
 bool gameWasForeground, gameWasFullscreen;
 readonly System.Collections.Generic.HashSet<uint> trackedNonHeroes = new System.Collections.Generic.HashSet<uint>();
 const string ObserverWardCode = "o033";
 const string MapObserverWardCode = "o004";
 static readonly System.Collections.Generic.HashSet<string> courierCodes=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal){
  "n0KZ","e01H",
  "o100","o101","o102","o103","o104","o105","o106","o107","o108","o109","o10A","o10B","o10C","o10D","o10E",
  "o200","o201","o202","o203","o204","o205"
 };
 const string ProximityMineCode="o01V";
 const string StasisTrapCode="o01U";
 const string RemoteMineCode="o01W";
 const string LevelThreeRemoteMineCode="o01X";
 static readonly System.Collections.Generic.HashSet<string> mineCodes=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal){
  "o01Q","o01R","o01S","o01T",ProximityMineCode,StasisTrapCode,RemoteMineCode,LevelThreeRemoteMineCode
 };
 const string TechiesHeroCode="H01V";
 uint? landMineOwner;
 const string SentryWardCode = "o034";
 const string MapSentryWardCode = "oeye";
 readonly System.Collections.Generic.HashSet<uint> trackedUnits = new System.Collections.Generic.HashSet<uint>();
 readonly System.Collections.Generic.HashSet<uint> trackedSignatures = new System.Collections.Generic.HashSet<uint>();
 int trackedProcess;
 long gameModuleStart, gameModuleEnd;
 long trackedSelection;
 DateTime nextDiscovery;
 volatile int discoveryIntervalSeconds=10;
 int appliedDiscoveryIntervalSeconds=10;
 readonly string discoverySettings=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"War3FriendlyOverlay-scan.ini");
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
 readonly bool liveDiagnostics=Environment.GetEnvironmentVariable("WAR3_OVERLAY_DIAGNOSTICS")=="1";
 readonly System.Collections.Generic.List<string> wardDiagnostics=new System.Collections.Generic.List<string>();
 DateTime nextLiveDiagnostic;
 string lastScanError="",lastDiscoveryError="";
 volatile string displayDiagnostic="UI not updated";
 public Overlay(int[] layout) {
  this.layout=layout;
  try {
   int seconds;
   if(File.Exists(discoverySettings) && int.TryParse(File.ReadAllText(discoverySettings).Trim(),out seconds) &&
      (seconds==5 || seconds==10 || seconds==15)) discoveryIntervalSeconds=seconds;
  } catch(IOException) { } catch(UnauthorizedAccessException) { }
  string iconDirectory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hero-icons");
  if(Directory.Exists(iconDirectory)) foreach(string file in Directory.GetFiles(iconDirectory,"*.png")) {
   try { using(var image=Image.FromFile(file)) heroIcons[Path.GetFileNameWithoutExtension(file)]=new Bitmap(image); }
   catch(ArgumentException) { }
   catch(IOException) { }
   catch(OutOfMemoryException) { }
  }
  FormBorderStyle=FormBorderStyle.None;
  BackColor=Color.Magenta;
  TransparencyKey=BackColor;
  TopMost=true;
  ShowInTaskbar=false;
  StartPosition=FormStartPosition.Manual;
  DoubleBuffered=true;
  timer.Interval=100;
  timer.Tick+=delegate {
   var previousBounds=mapBounds;
   mapBounds=UpdateGameWindow();
   var current=displayedMarkers;
   if(liveDiagnostics) displayDiagnostic=String.Format("map={0} visible={1} wards={2}",mapBounds,Visible,
    String.Join(";",current.Where(m=>IsObserverWard(m.Item1)).Select(m=>String.Format("{0}:{1}@{2:F0},{3:F0}",m.Item1,m.Item4,m.Item2,m.Item3)).ToArray()));
   bool showBlink=(blinkClock.ElapsedMilliseconds/BlinkHalfPeriodMs)%2==0;
   bool blinkChanged=showBlink!=blinkVisible;
   blinkVisible=showBlink;
   if(previousBounds!=mapBounds || paintedMarkers!=current ||
      (blinkChanged && !mapBounds.IsEmpty && current.Any(IsLowHealthEnemy))){
    paintedMarkers=current;
    Invalidate();
   }
  };
 }
 void RunLive() {
  using(var stop=new System.Threading.ManualResetEvent(false)){
   var sampler=new System.Threading.Thread(delegate() {
    var clock=new Stopwatch();
    do {
     clock.Restart();
     RefreshMarkers(false);
     if(!SameVisualMarkers()) displayedMarkers=markers.ToArray();
     WriteLiveDiagnostic();
    } while(!stop.WaitOne(Math.Max(25,100-(int)clock.ElapsedMilliseconds)));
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
 bool SameVisualMarkers() {
  var previous=displayedMarkers;
  if(previous.Length!=markers.Count) return false;
  for(int i=0;i<previous.Length;i++){
   var a=previous[i];
   var b=markers[i];
   if(a.Item1!=b.Item1 || a.Item2!=b.Item2 || a.Item3!=b.Item3 ||
      a.Item4!=b.Item4 || a.Item5!=b.Item5 ||
      a.Item6.Item6!=b.Item6.Item6 || a.Item6.Item7!=b.Item6.Item7 ||
      IsLowHealthEnemy(a)!=IsLowHealthEnemy(b)) return false;
  }
  return true;
 }
 void WriteLiveDiagnostic() {
  if(!liveDiagnostics || DateTime.UtcNow<nextLiveDiagnostic) return;
  nextLiveDiagnostic=DateTime.UtcNow.AddSeconds(2);
  string text=String.Format("{0:O} process={1} selection=0x{2:X} discovery={3} stats={4} next={5:O} markers={6} tracked={7} {8}\nwards={9}\nscanError={10} discoveryError={11}\n",
   DateTime.UtcNow,trackedProcess,trackedSelection,discovery==null ? "idle" : discovery.Status.ToString(),
   statSearch==null ? "idle" : statSearch.Status.ToString(),nextDiscovery,markers.Count,trackedUnits.Count,displayDiagnostic,
   String.Join(";",wardDiagnostics.ToArray()),lastScanError,lastDiscoveryError);
  try {
   string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"War3FriendlyOverlay-live.txt");
   if(File.Exists(path) && new FileInfo(path).Length>1048576) File.WriteAllText(path,text);
   else File.AppendAllText(path,text);
  } catch(IOException) { } catch(UnauthorizedAccessException) { }
 }
 static bool IsLowHealthEnemy(Tuple<string,float,float,string,uint,HeroStats> marker) {
  var stats=marker.Item6;
  return marker.Item4=="Enemy" && !stats.Item6 && !stats.Item7 &&
   stats.Item1.HasValue && stats.Item1.Value<LowEnemyHealth;
 }
 protected override bool ShowWithoutActivation { get {return true;} }
 static readonly IntPtr HwndTopMost = new IntPtr(-1);
 static readonly IntPtr HwndNoTopMost = new IntPtr(-2);
 const uint SwpNoSize = 0x0001;
 const uint SwpNoMove = 0x0002;
 const uint SwpNoZOrder = 0x0004;
 const uint SwpNoActivate = 0x0010;
 const uint SwpFrameChanged = 0x0020;
 const uint GwHwndPrev = 3;
 const int GwlStyle = -16;
 const uint WindowFrame = 0x00C40000;
 const uint WindowPopup = 0x80000000;
 [StructLayout(LayoutKind.Sequential)]
 struct NativeRect { public int Left, Top, Right, Bottom; }
 [StructLayout(LayoutKind.Sequential)]
 struct NativePoint { public int X, Y; }
 [StructLayout(LayoutKind.Sequential)]
 struct WindowPlacement {
  public int Length, Flags, ShowCommand;
  public NativePoint MinPosition, MaxPosition;
  public NativeRect NormalPosition;
 }
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out NativeRect rect);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
 [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref NativePoint point);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
 [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
 [DllImport("user32.dll")] static extern uint GetWindowLong(IntPtr window,int index);
 [DllImport("user32.dll")] static extern uint SetWindowLong(IntPtr window,int index,uint value);
 [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr window,ref WindowPlacement placement);
 [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr window,ref WindowPlacement placement);
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

 Rectangle UpdateGameWindow() {
  if(!IsHandleCreated || !Visible) return Rectangle.Empty;
  IntPtr foreground=GetForegroundWindow();
  IntPtr window=foreground;
  if(window==IntPtr.Zero || (window!=gameWindow && !IsGameWindow(window))){
   window=gameWindow;
   if(!IsWindow(window)) window=FindGameWindow();
  }
  if(window==IntPtr.Zero){
   gameWindow=IntPtr.Zero;
   gameWasForeground=false;
   gameWasFullscreen=false;
   return Rectangle.Empty;
  }

  int clientWidth, clientHeight;
  var origin=new NativePoint();
  var screen=Screen.FromHandle(window).Bounds;
  bool fullscreen=false;
  if(IsIconic(window)){
   origin.X=screen.X;
   origin.Y=screen.Y;
   clientWidth=screen.Width;
   clientHeight=screen.Height;
  } else {
   NativeRect client;
   if(!GetClientRect(window,out client) || !ClientToScreen(window,ref origin)) return Rectangle.Empty;
   clientWidth=client.Right-client.Left;
   clientHeight=client.Bottom-client.Top;
   fullscreen=new Rectangle(origin.X,origin.Y,clientWidth,clientHeight).Contains(screen);
  }
  if(clientWidth<=0 || clientHeight<=0) return Rectangle.Empty;
  bool gameIsForeground=window==foreground;
  bool raise=gameIsForeground &&
    (!gameWasForeground || window!=gameWindow || (fullscreen && !gameWasFullscreen) || IsAboveOverlay(window));
  var minimap=ScaleMapBounds(layout,new Rectangle(origin.X,origin.Y,clientWidth,clientHeight));
  var targetBounds=minimap;
  targetBounds.Inflate(MaxMapMarkerSize,MaxMapMarkerSize);
  if(raise) SetWindowPos(Handle,HwndNoTopMost,0,0,0,0,SwpNoActivate|SwpNoMove|SwpNoSize);
  if(raise || overlayBounds!=targetBounds){
   if(!SetWindowPos(Handle,HwndTopMost,targetBounds.X,targetBounds.Y,targetBounds.Width,targetBounds.Height,SwpNoActivate)){
    overlayBounds=Rectangle.Empty;
    return Rectangle.Empty;
   }
   overlayBounds=targetBounds;
  }
  gameWindow=window;
  gameWasForeground=gameIsForeground;
  gameWasFullscreen=fullscreen;
  if(raise) Invalidate();
  minimap.Offset(-targetBounds.X,-targetBounds.Y);
  return minimap;
 }
 static Rectangle ScaleMapBounds(int[] layout,Rectangle client) {
  double scaleX=(double)client.Width/layout[8], scaleY=(double)client.Height/layout[9];
  return new Rectangle(client.Left+(int)Math.Round(layout[0]*scaleX),client.Top+(int)Math.Round(layout[1]*scaleY),
   Math.Max(1,(int)Math.Round(layout[2]*scaleX)),Math.Max(1,(int)Math.Round(layout[3]*scaleY)));
 }
 bool IsAboveOverlay(IntPtr game) {
  for(IntPtr window=GetWindow(Handle,GwHwndPrev);window!=IntPtr.Zero;window=GetWindow(window,GwHwndPrev)){
   if(window==game) return true;
  }
  return false;
 }
 bool SetBorderless() {
  IntPtr window=IsWindow(gameWindow) ? gameWindow : FindGameWindow();
  if(window==IntPtr.Zero || IsIconic(window)) return false;
  uint style=GetWindowLong(window,GwlStyle);
  if(style==0) return false;
  var screen=Screen.FromHandle(window).Bounds;
  NativeRect bounds;
  if((style&WindowFrame)==0 && GetWindowRect(window,out bounds) &&
     Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom)==screen) return false;
  var placement=new WindowPlacement{Length=Marshal.SizeOf(typeof(WindowPlacement))};
  if(!GetWindowPlacement(window,ref placement)) return false;
  if(SetWindowLong(window,GwlStyle,(style&~WindowFrame)|WindowPopup)==0) return false;
  borderlessWindow=window;
  windowedStyle=style;
  windowedPlacement=placement;
  if(SetWindowPos(window,IntPtr.Zero,screen.X,screen.Y,screen.Width,screen.Height,
    SwpFrameChanged|SwpNoActivate|SwpNoZOrder)) return true;
  RestoreWindowFrame();
  return false;
 }
 void RestoreWindowFrame() {
  if(IsWindow(borderlessWindow)){
   SetWindowLong(borderlessWindow,GwlStyle,windowedStyle);
   SetWindowPos(borderlessWindow,IntPtr.Zero,0,0,0,0,
    SwpFrameChanged|SwpNoActivate|SwpNoZOrder|SwpNoMove|SwpNoSize);
   SetWindowPlacement(borderlessWindow,ref windowedPlacement);
  }
  borderlessWindow=IntPtr.Zero;
 }
 static bool IsGameWindow(IntPtr window) {
  uint processId;
  if(GetWindowThreadProcessId(window,out processId)==0) return false;
  try {
   using(var process=Process.GetProcessById((int)processId)) return IsWar3Process(process.ProcessName);
  } catch(ArgumentException) {
   return false;
  } catch(InvalidOperationException) {
   return false;
  }
 }
 static IntPtr FindGameWindow() {
  IntPtr window=IntPtr.Zero;
  foreach(var game in Process.GetProcessesByName("War3").Concat(Process.GetProcessesByName("16_war3"))) using(game) {
   if(window==IntPtr.Zero) window=game.MainWindowHandle;
  }
  return window;
 }
 protected override CreateParams CreateParams {
  get { var p=base.CreateParams; p.ExStyle|=0x08000000|0x20|0x80; return p; }
 }
 Font mapLabelFont;
 int mapLabelFontSize;
 const int MaxMapMarkerSize=64;
 // The native hero circles use a slightly shorter vertical span than the terrain frame.
 const float HeroMinimapHeightScale=0.966f;
 static int GetMapMarkerSize(Size minimap){
  const double markerFraction=0.05;
  int size=(int)Math.Round(Math.Min(minimap.Width,minimap.Height)*markerFraction);
  return Math.Max(16,Math.Min(MaxMapMarkerSize,size));
 }
 protected override void OnPaint(PaintEventArgs e) {
  base.OnPaint(e);
  if(mapBounds.IsEmpty) return;
  var map=mapBounds;
  int markerSize=GetMapMarkerSize(map.Size);
  e.Graphics.DrawRectangle(Pens.Cyan,map);
  foreach(var marker in displayedMarkers) {
   if(marker.Item4=="Self" || marker.Item4=="Friendly") continue;
   if(marker.Item6.Item6 || marker.Item6.Item7) continue;
   float x=map.Left+(marker.Item2-layout[4])*map.Width/(layout[6]-layout[4]);
   float y=map.Top+(layout[7]-marker.Item3)*map.Height/(layout[7]-layout[5]);
   if(x<map.Left || x>map.Right || y<map.Top || y>map.Bottom)continue;
   uint rawCode=UnitCodeValue(marker.Item1);
   if(IsRuneCode(rawCode)){
    string labels="速双幻隐金奥回";
    int runeIndex=(int)(rawCode-0x49303542u);
    DrawMapLabel(e.Graphics,labels[runeIndex].ToString(),x,y,runeIndex==4 ? Color.Gold : Color.Violet,markerSize);
    continue;
   }
   if(IsObserverWard(marker.Item1)){
    if(marker.Item4=="Enemy")
     DrawMapDot(e.Graphics,Brushes.Red,x,y,markerSize/4f);
    continue;
   }
   if(IsSentryWard(marker.Item1)){
    DrawMapLabel(e.Graphics,"G",x,y,Color.DeepSkyBlue,markerSize);
    continue;
   }
   if(mineCodes.Contains(marker.Item1)){
    bool proximity=marker.Item1==ProximityMineCode;
    bool stasis=marker.Item1==StasisTrapCode;
    bool remote=marker.Item1==RemoteMineCode || marker.Item1==LevelThreeRemoteMineCode;
    DrawMapLabel(e.Graphics,stasis ? "T" : (proximity || remote) ? "P" : "M",x,y,stasis ? Color.DeepSkyBlue : (proximity || remote) ? Color.Yellow : Color.Orange,markerSize);
    continue;
   }
   bool friendly=marker.Item4=="Self" || marker.Item4=="Friendly";
   if(IsCourier(marker.Item1)){
    DrawMapLabel(e.Graphics,"$",x,y,friendly ? Color.Lime : Color.Red,markerSize);
    continue;
   }
   if(friendly){
    DrawMapDot(e.Graphics,Brushes.Lime,x,y,markerSize*3f/8f);
   } else if(marker.Item4=="Enemy" && (blinkVisible || !IsLowHealthEnemy(marker))){
    float heroY=map.Top+(y-map.Top)*HeroMinimapHeightScale;
    Bitmap icon;
    if(heroIcons.TryGetValue(marker.Item1,out icon)) {
     int portraitSize=Math.Min(MaxMapMarkerSize,(int)Math.Ceiling(markerSize*1.2));
     var bounds=new Rectangle((int)Math.Round(x-portraitSize/2.0),
      (int)Math.Round(heroY-portraitSize/2.0),portraitSize,portraitSize);
     e.Graphics.DrawImage(icon,bounds);
     e.Graphics.DrawRectangle(Pens.Red,bounds);
    } else DrawMapLabel(e.Graphics,marker.Item5.ToString(),x,heroY,Color.Red,markerSize);
   }
  }
 }
 protected override void Dispose(bool disposing) {
  if(disposing) {
   timer.Dispose();
   if(mapLabelFont!=null) mapLabelFont.Dispose();
   foreach(var icon in heroIcons.Values) icon.Dispose();
   heroIcons.Clear();
  }
  base.Dispose(disposing);
 }
 static void DrawMapDot(Graphics graphics,Brush brush,float x,float y,float size) {
  graphics.FillEllipse(brush,x-size/2,y-size/2,size,size);
 }
 void DrawMapLabel(Graphics graphics,string text,float x,float y,Color color,int markerSize) {
  int fontSize=(int)Math.Round(markerSize*0.75);
  if(mapLabelFont==null || fontSize!=mapLabelFontSize){
   if(mapLabelFont!=null) mapLabelFont.Dispose();
   mapLabelFont=new Font(Font.FontFamily,fontSize,FontStyle.Bold,GraphicsUnit.Pixel);
   mapLabelFontSize=fontSize;
  }
  var bounds=new Rectangle((int)Math.Round(x-markerSize),(int)Math.Round(y-markerSize/2.0),
   markerSize*2,markerSize);
  TextRenderer.DrawText(graphics,text,mapLabelFont,bounds,color,
   TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
 }
 static bool IsWar3Process(string name) {
  return name.Equals("War3",StringComparison.OrdinalIgnoreCase) ||
         name.Equals("16_war3",StringComparison.OrdinalIgnoreCase);
 }
 void RefreshMarkers(bool check) {
  markers.Clear();
  if(liveDiagnostics) wardDiagnostics.Clear();
  bool gameFound=false;
  foreach(var game in Process.GetProcessesByName("War3").Concat(Process.GetProcessesByName("16_war3"))) using(game) {
   gameFound=true;
   if(trackedProcess!=game.Id){
    trackedProcess=game.Id;
    gameModuleStart=gameModuleEnd=0;
    landMineOwner=null;
    trackedSelection=0;
    trackedUnits.Clear();
   trackedNonHeroes.Clear();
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
   catch(Exception error) { if(check)throw; lastScanError=error.ToString(); markers.Clear(); }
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
   markers.AddRange(lastMarkers.Where(marker=>!IsRuneCode(UnitCodeValue(marker.Item1))));
  }
 }
 const int GroundRuneSignatureRva=0x95651C;
 const int RuneStateOffset=0x0C;
 const int RunePositionOffset=0x14;
 const int RuneCodeOffset=0x1C;
 const uint RuneHiddenFlag=0x01;
 uint groundRuneSignature;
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
 static string Relation(uint owner, uint localSlot,bool courier) {
  if(owner == localSlot) return "Self";
  int ownerTeam = Team(owner), localTeam = Team(localSlot);
  if(courier){
   // This map assigns shared couriers to the two faction slots.
   if(owner==13) ownerTeam=1;
   if(owner==14) ownerTeam=2;
  }
  if(ownerTeam == 0 || localTeam == 0) return "Unknown";
  return ownerTeam == localTeam ? "Friendly" : "Enemy";
 }
 bool IsMarkerCandidate(uint unit,System.Collections.Generic.HashSet<uint> signatures){
  uint signature=U(unit);
  return signature==groundRuneSignature || signatures.Contains(signature) ||
         IsKnownNonHeroCode(U((long)unit+0x30));
 }
 static bool IsRuneCode(uint code){
  return code>=0x49303542u && code<=0x49303548u;
 }
 bool AddGroundRune(uint item){
  byte[] fields=Read((long)item+RuneStateOffset,RuneCodeOffset-RuneStateOffset+4);
  uint code=BitConverter.ToUInt32(fields,RuneCodeOffset-RuneStateOffset);
  if(!IsRuneCode(code) || (BitConverter.ToUInt32(fields,0)&RuneHiddenFlag)!=0) return false;
  uint position=BitConverter.ToUInt32(fields,RunePositionOffset-RuneStateOffset);
  if(position<0x10000) return false;
  byte[] coordinates=Read((long)position+0x88,8);
  float x=BitConverter.ToSingle(coordinates,0),y=BitConverter.ToSingle(coordinates,4);
  if(!(x>=layout[4] && x<=layout[6] && y>=layout[5] && y<=layout[7])) return false;
  string name=new string(new[]{(char)(code>>24),(char)((code>>16)&255),(char)((code>>8)&255),(char)(code&255)});
  markers.Add(Tuple.Create(name,x,y,"Rune",0u,new HeroStats(null,null,null,null,null,false,false)));
  trackedUnits.Add(item);
  trackedNonHeroes.Add(item);
  if(recordObjects) objectReport.Add(String.Format("Rune {0} X={1:F2} Y={2:F2}",name,x,y));
  return true;
 }
 bool AddHero(uint unit, uint localSlot) {
  if(groundRuneSignature!=0 && U(unit)==groundRuneSignature) return AddGroundRune(unit);
  uint owner=U(unit+OwnerSlotOffset);
  byte[] code = Read(unit + 0x30, 4);
  Array.Reverse(code);
  foreach (byte c in code) if (!Char.IsLetterOrDigit((char)c) || c > 127) return false;
  string unitCode=System.Text.Encoding.ASCII.GetString(code);
  bool ward=IsObserverWard(unitCode) || IsSentryWard(unitCode);
  bool courier=IsCourier(unitCode);
  bool mine=mineCodes.Contains(unitCode);
  bool nonHero=ward || courier || mine;
  if(!landMineOwner.HasValue && unitCode==TechiesHeroCode && Team(owner)!=0) landMineOwner=owner;
  string relation=Relation(owner,localSlot,courier);
  if(recordObjects && !nonHero && owner<12 && U((long)unit+HeroAttributesOffset)<0x10000){
   var coordinates=Read((long)unit+PositionOffset,8);
   float candidateX=BitConverter.ToSingle(coordinates,0), candidateY=BitConverter.ToSingle(coordinates,4);
   if(candidateX>=layout[4] && candidateX<=layout[6] && candidateY>=layout[5] && candidateY<=layout[7])
    objectReport.Add(String.Format("Non-hero {0} slot={1} flags=0x{2:X8} X={3:F2} Y={4:F2} address=0x{5:X8}",
     unitCode,owner,U((long)unit+UnitFlagsOffset),candidateX,candidateY,unit));
  }
  if(ward){
   uint flags=U((long)unit+UnitFlagsOffset);
   if(liveDiagnostics) wardDiagnostics.Add(String.Format("0x{0:X}:{1}:{2}:flags=0x{3:X8}",unit,unitCode,relation,flags));
   if(recordObjects) objectReport.Add(String.Format("Ward candidate {0} slot={1} flags=0x{2:X8} address=0x{3:X8}",unitCode,owner,flags,unit));
   if(owner>=12 || (flags&(WardActiveFlag|UnitDeadFlag))!=WardActiveFlag) return false;
  } else if(courier){
   uint flags=U((long)unit+UnitFlagsOffset);
   if((relation!="Self" && relation!="Friendly" && relation!="Enemy") ||
      (flags&(UnitDeadFlag|UnitIllusionFlag))!=0) return false;
  } else if(mine){
   uint flags=U((long)unit+UnitFlagsOffset);
   if(recordObjects && unitCode==ProximityMineCode)
    objectReport.Add(String.Format("Remote mine candidate slot={0} flags=0x{1:X8}",owner,flags));
   if(owner!=(landMineOwner ?? localSlot) ||
      (flags&(WardActiveFlag|UnitDeadFlag|UnitIllusionFlag))!=WardActiveFlag) return false;
  } else if(U((long)unit+HeroAttributesOffset)<0x10000){
   return false;
  }
  byte[] position = Read(unit + PositionOffset, 8);
  float x = BitConverter.ToSingle(position, 0), y = BitConverter.ToSingle(position, 4);
  if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return false;
  var stats=nonHero ? new HeroStats(null,null,null,null,null,false,false) : GetStats(unit);
  markers.Add(Tuple.Create(unitCode,x,y,relation,owner,stats));
  if(nonHero) trackedNonHeroes.Add(unit);
  else trackedNonHeroes.Remove(unit);
  trackedUnits.Add(unit);
  if(recordObjects && ward) objectReport.Add(String.Format("Ward {0} slot={1} X={2:F2} Y={3:F2}",unitCode,owner,x,y));
  if(recordObjects && courier) objectReport.Add(String.Format("Courier {0} slot={1} {2} X={3:F2} Y={4:F2}",unitCode,owner,relation,x,y));
  if(recordObjects && mine) objectReport.Add(String.Format("{0} {1} slot={2} view={3} X={4:F2} Y={5:F2}",
   unitCode==RemoteMineCode || unitCode==LevelThreeRemoteMineCode || unitCode==ProximityMineCode ? "Remote mine" : unitCode==StasisTrapCode ? "Stasis trap" : "Land mine",unitCode,owner,localSlot,x,y));
  if(recordObjects && !nonHero) objectReport.Add(String.Format("{0} address=0x{1:X8} owner={2} local={3}",unitCode,unit,owner,localSlot));
  return true;
 }
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 [ThreadStatic] static IntPtr h;
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool ReadProcessMemory(IntPtr p,IntPtr a,byte[] b,UIntPtr n,out UIntPtr got);
 static IntPtr RemoteAddress(long address) {
  if(address<0 || address>uint.MaxValue) throw new ArgumentOutOfRangeException("address");
  return new IntPtr(unchecked((int)address));
 }
 static byte[] Read(long a,int n) {
  byte[] b=new byte[n]; UIntPtr got;
  if(!ReadProcessMemory(h,RemoteAddress(a),b,(UIntPtr)n,out got)||got.ToUInt64()!=(ulong)n) throw new Exception("Read failed at "+a.ToString("X")+" error "+Marshal.GetLastWin32Error());
  return b;
 }
 static uint U(long a) {return BitConverter.ToUInt32(Read(a,4),0);}
 [StructLayout(LayoutKind.Sequential)]
 struct MemoryRegion {
  public uint Base, AllocationBase, AllocationProtect, Size, State, Protect, Type;
 }
 [DllImport("kernel32.dll")]
 static extern UIntPtr VirtualQueryEx(IntPtr process,IntPtr address,out MemoryRegion region,UIntPtr length);

 static bool IsObserverWard(string code) {
  return code==ObserverWardCode || code==MapObserverWardCode;
 }
 static bool IsSentryWard(string code) {
  return code==SentryWardCode || code==MapSentryWardCode;
 }
 static bool IsCourier(string code) {
  return courierCodes.Contains(code);
 }
 static uint UnitCodeValue(string code) {
  return ((uint)code[0]<<24)|((uint)code[1]<<16)|((uint)code[2]<<8)|code[3];
 }
 static readonly System.Collections.Generic.HashSet<uint> knownNonHeroCodes=new System.Collections.Generic.HashSet<uint>(
  courierCodes.Concat(mineCodes).Concat(new[]{ObserverWardCode,MapObserverWardCode,SentryWardCode,MapSentryWardCode}).Select(UnitCodeValue));
 static bool IsKnownNonHeroCode(uint code) {
  return knownNonHeroCodes.Contains(code);
 }
 static void YieldBetweenScanChunks(Stopwatch workSlice){
  if(workSlice==null || workSlice.ElapsedMilliseconds<8) return;
  System.Threading.Thread.Sleep(4);
  workSlice.Restart();
 }
 void CheckPrivateRegions(System.Collections.Generic.HashSet<uint> signatures,
                          System.Collections.Generic.HashSet<uint> seen,long moduleStart,long moduleEnd,Action<uint> visit,bool throttle=false) {
  var workSlice=throttle ? Stopwatch.StartNew() : null;
  var buffer=new byte[65536];
  var regionSize=(UIntPtr)Marshal.SizeOf(typeof(MemoryRegion));
  for(long address=0x10000;address<0x100000000L;){
   MemoryRegion region;
   if(VirtualQueryEx(h,RemoteAddress(address),out region,regionSize)==UIntPtr.Zero) break;
   long end=(long)region.Base+region.Size;
   if(end<=address) break;
   address=end;
   if(region.State!=0x1000 || region.Type!=0x20000 || (region.Protect&0x100)!=0) continue;
   if((region.Protect&0xff)!=4 && (region.Protect&0xff)!=8) continue;
   for(long chunk=region.Base;chunk<end;chunk+=buffer.Length){
    YieldBetweenScanChunks(workSlice);
    int size=(int)Math.Min(buffer.Length,end-chunk);
    UIntPtr got;
    if(!ReadProcessMemory(h,RemoteAddress(chunk),buffer,(UIntPtr)size,out got)) continue;
    int read=(int)got.ToUInt32();
    for(int offset=0;offset+4<=read;offset+=4){
     uint value=BitConverter.ToUInt32(buffer,offset);
     uint unit=(uint)(chunk+offset);
     if(value!=moduleStart+GroundRuneSignatureRva && !signatures.Contains(value)){
      if(!IsKnownNonHeroCode(value) || unit<0x10030) continue;
      unit-=0x30;
      try {
       uint signature=offset>=0x30 ? BitConverter.ToUInt32(buffer,offset-0x30) : U(unit);
       if(signature<moduleStart || signature>=moduleEnd) continue;
      } catch(Exception) { continue; }
     }
     if(!seen.Add(unit)) continue;
     visit(unit);
    }
   }
  }

 }
 void PollDiscovery(int processId,long selection,System.Collections.Generic.HashSet<uint> signatures,
                    System.Collections.Generic.HashSet<uint> seen,uint player,long moduleStart,long moduleEnd) {
  int interval=discoveryIntervalSeconds;
  if(interval!=appliedDiscoveryIntervalSeconds){
   appliedDiscoveryIntervalSeconds=interval;
   nextDiscovery=DateTime.MinValue;
  }
  if(discovery!=null && discovery.IsCompleted){
   if(discovery.IsFaulted){
    lastDiscoveryError=discovery.Exception.ToString();
    Debug.WriteLine(discovery.Exception);
   } else if(discoveryProcess==processId && discoverySelection==selection){
    foreach(uint unit in discovery.Result){
     if(!seen.Add(unit)) continue;
     try {
      if(IsMarkerCandidate(unit,signatures)) AddHero(unit,player);
     } catch(Exception) { }
    }
   }
   discovery=null;
   if(discoveryProcess==processId && discoverySelection==selection)
    nextDiscovery=DateTime.UtcNow.AddSeconds(interval);
  }
  if(discovery!=null || statSearch!=null || DateTime.UtcNow<nextDiscovery) return;

  discoveryProcess=processId;
  discoverySelection=selection;
  var searchSignatures=new System.Collections.Generic.HashSet<uint>(signatures);
  var excludedUnits=new System.Collections.Generic.HashSet<uint>(seen);
  discovery=System.Threading.Tasks.Task.Factory.StartNew(delegate {
   var found=new System.Collections.Generic.List<uint>();
   h=OpenProcess(0x410,false,processId);
   if(h==IntPtr.Zero) return found.ToArray();
   try {
    CheckPrivateRegions(searchSignatures,excludedUnits,moduleStart,moduleEnd,found.Add,true);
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
   if(trackedNonHeroes.Contains(unit)) continue;
   try { keys[GetStatKey(unit)]=unit; } catch(Exception) { }
  }
  return keys;
 }
 static System.Collections.Generic.Dictionary<uint,Tuple<long,long>> FindStats(int processId,
   System.Collections.Generic.Dictionary<Tuple<uint,uint,uint,uint>,uint> keys,bool throttle=false){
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
   var workSlice=throttle ? Stopwatch.StartNew() : null;
   var buffer=new byte[65536];
   var regionSize=(UIntPtr)Marshal.SizeOf(typeof(MemoryRegion));
   for(long address=0x10000;address<0x100000000L;){
    MemoryRegion region;
    if(VirtualQueryEx(process,RemoteAddress(address),out region,regionSize)==UIntPtr.Zero) break;
    long end=(long)region.Base+region.Size;
    if(end<=address) break;
    address=end;
    if(region.State!=0x1000 || region.Type!=0x20000 || (region.Protect&0x100)!=0) continue;
    uint protect=region.Protect&255;
    if(protect!=2 && protect!=4 && protect!=8 && protect!=0x20 && protect!=0x40 && protect!=0x80) continue;
    const int recordSize=0x78;
    for(long start=region.Base;start<end;start+=buffer.Length-recordSize){
     YieldBetweenScanChunks(workSlice);
     UIntPtr got;
     if(!ReadProcessMemory(process,RemoteAddress(start),buffer,(UIntPtr)Math.Min(buffer.Length,end-start),out got)) continue;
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
   if(statProcess==processId && statSelection==selection)
    nextStatSearch=DateTime.UtcNow.AddSeconds(30);
  }
  if(statSearch!=null || discovery!=null || DateTime.UtcNow<nextStatSearch || trackedUnits.All(unit=>trackedNonHeroes.Contains(unit) || statLocations.ContainsKey(unit))) return;
  var keys=GetStatKeys();
  if(keys.Count==0) return;
  statProcess=processId;
  statSelection=selection;
  statSearch=System.Threading.Tasks.Task.Factory.StartNew(()=>FindStats(processId,keys,true));
 }
 void AppendStatsReport(){
  if(trackedUnits.Count==0) return;
  var keys=GetStatKeysForReport();
  foreach(var entry in FindStats(trackedProcess,keys)) statLocations[entry.Key]=entry.Value;
  IntPtr process=OpenProcess(0x410,false,trackedProcess);
  if(process==IntPtr.Zero) return;
  h=process;
  try {
   foreach(uint unit in trackedUnits.Where(unit=>!trackedNonHeroes.Contains(unit)).OrderBy(unit=>U((long)unit+OwnerSlotOffset))){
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
  if(gameModuleStart==0){
   foreach(ProcessModule module in game.Modules){
    if(!module.ModuleName.Equals("Game.dll",StringComparison.OrdinalIgnoreCase)) continue;
    if(module.FileVersionInfo.FileVersion!="1.27.0.52240")
     throw new Exception("Unsupported Game.dll version: "+module.FileVersionInfo.FileVersion);
    gameModuleStart=(uint)module.BaseAddress.ToInt32();
    gameModuleEnd=gameModuleStart+module.ModuleMemorySize;
    break;
   }
   if(gameModuleStart==0) throw new Exception("Game.dll absent");
  }
  long b=gameModuleStart, moduleEnd=gameModuleEnd;
  groundRuneSignature=(uint)(b+GroundRuneSignatureRva);
  long selection=U(b+0xBE4238);
  if(selection==0)return;
  if(trackedSelection!=selection){
   trackedSelection=selection;
   statLocations.Clear();
   nextStatSearch=DateTime.MinValue;
   trackedUnits.Clear();
   trackedNonHeroes.Clear();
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
      if(check){
       byte[] code=Read(unit+0x30,4);
       Array.Reverse(code);
       objectReport.Add(String.Format("Selected {0} owner={1} selectionSlot={2} address=0x{3:X8}",
        System.Text.Encoding.ASCII.GetString(code),U(unit+OwnerSlotOffset),slot,unit));
      }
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
  if(!check){
   foreach(uint unit in new System.Collections.Generic.List<uint>(trackedUnits)){
    if(!seen.Add(unit)) continue;
    try {
     if((IsMarkerCandidate(unit,signatures)) && AddHero(unit,(uint)player)) continue;
    } catch(Exception) { }
    trackedUnits.Remove(unit);
    trackedNonHeroes.Remove(unit);
   }
   PollDiscovery(game.Id,selection,signatures,seen,(uint)player,b,moduleEnd);
   PollStats(game.Id,selection);
   return;
  }

  uint table=0;
  try {
   uint tableState=U(b+0xBE40A8);
   if(tableState>=0x10000) table=U((long)tableState+12);
  } catch(Exception) { }

  for(int block=0;table>=0x10000 && block<256;block++){
   byte[] raw;
   try { raw=Read(table+4096L*block,4096); }
   catch(Exception) { continue; }
   readableBlocks++;
   for(int i=check ? 0 : 4;i<raw.Length;i+=check ? 4 : 8){
    uint unit=BitConverter.ToUInt32(raw,i);
    if(unit<0x10000 || (unit&3)!=0) continue;
    int lane=(i&4)/4;
    if(check && selectedUnits.Contains(unit)) knownEntries[lane]++;
    try {
     if(!IsMarkerCandidate(unit,signatures)) continue;
     if(!seen.Add(unit)) continue;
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
   CheckPrivateRegions(signatures,seen,b,moduleEnd,delegate(uint unit){
    try { AddHero(unit,(uint)player); } catch(Exception) { }
   });
   scanReport+=Environment.NewLine+"Additional private-memory candidates: "+(markers.Count-initial);
  }
 }
 static int[] LoadLayout(string settings) {
  int[] values=File.Exists(settings)
   ? Array.ConvertAll(File.ReadAllText(settings).Split((char[])null,StringSplitOptions.RemoveEmptyEntries),int.Parse)
   : new[]{-7424,-7424,7424,7424};
  if(values.Length==4) values=new[]{27,819,326,248,values[0],values[1],values[2],values[3],ReferenceWidth,ReferenceHeight};
  if(values.Length==8) values=values.Concat(new[]{ReferenceWidth,ReferenceHeight}).ToArray();
  if(values.Length!=10 || values[2]<=0 || values[3]<=0 || values[6]<=values[4] ||
     values[7]<=values[5] || values[8]<=0 || values[9]<=0)
   throw new FormatException("Expected: minX minY maxX maxY or left top width height minX minY maxX maxY [referenceWidth referenceHeight].");
  return values;
 }
 ToolStripMenuItem CreateScanIntervalMenu() {
  var menu=new ToolStripMenuItem("新单位扫描间隔");
  foreach(int seconds in new[]{5,10,15}) {
   int value=seconds;
   var item=new ToolStripMenuItem(value+" 秒"){Checked=discoveryIntervalSeconds==value};
   item.Click+=delegate {
    try { File.WriteAllText(discoverySettings,value.ToString()); }
    catch(Exception error) {
     if(!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
     MessageBox.Show("无法保存扫描间隔："+error.Message,"War3 Friendly Overlay");
     return;
    }
    discoveryIntervalSeconds=value;
    foreach(ToolStripMenuItem option in menu.DropDownItems) option.Checked=option==item;
   };
   menu.DropDownItems.Add(item);
  }
  return menu;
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
   int[] layout=LoadLayout(settings);
   try {
    if(!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware();
   } catch(EntryPointNotFoundException) { SetProcessDPIAware(); }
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
     var borderless=new ToolStripMenuItem("Borderless fullscreen");
     borderless.Click+=delegate {
      if(IsWindow(overlay.borderlessWindow)){
       overlay.RestoreWindowFrame();
       borderless.Checked=false;
      } else {
       borderless.Checked=overlay.SetBorderless();
       if(!borderless.Checked) tray.ShowBalloonTip(4000,"War3 Friendly Overlay",
        "War3 may already fill the screen. To change modes, first restore a normal War3 window using the platform's windowed option.",ToolTipIcon.Info);
      }
     };
     tray.ContextMenuStrip.Items.Add(borderless);
     tray.ContextMenuStrip.Items.Add(overlay.CreateScanIntervalMenu());
     tray.ContextMenuStrip.Items.Add("Exit",null,delegate {overlay.Close();});
     tray.Visible=true;

     try { overlay.RunLive(); }
     finally { overlay.RestoreWindowFrame(); }
    }
   }
  } catch(Exception e){MessageBox.Show(e.Message,"War3 Friendly Overlay");}
 }
}
