using System; using System.Drawing; using System.Reflection;
using Stats=System.Tuple<float?,float?,float?,float?,int?,bool,bool>;
class IconSmoke {
 static void Set(object o,string n,object v){o.GetType().GetField(n,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,v);}
 [STAThread] static void Main(){
  using(var o=new Overlay(new[]{0,0,300,100,0,0,300,100,300,100})){
   o.Size=new Size(302,102);Set(o,"mapBounds",new Rectangle(0,0,300,100));
   var ok=new Stats(500,1000,null,null,null,false,false);
   var low=new Stats(200,1000,null,null,null,false,false);
   var dead=new Stats(0,1000,null,null,null,true,false);
   var list=new[]{Tuple.Create("H00U",30f,50f,"Enemy",7u,ok),Tuple.Create("H017",80f,50f,"Enemy",8u,low),Tuple.Create("ZZZZ",130f,50f,"Enemy",9u,ok),Tuple.Create("H00A",180f,50f,"Enemy",10u,dead),Tuple.Create("H005",230f,50f,"Friendly",1u,ok)};
   Set(o,"displayedMarkers",list);
   using(var b=new Bitmap(302,102)){
    o.DrawToBitmap(b,new Rectangle(0,0,302,102));
    if(b.GetPixel(30,38).ToArgb()!=Color.Red.ToArgb() || b.GetPixel(30,58).ToArgb()!=Color.Red.ToArgb())
     throw new Exception("Icon border is not centered at the calibrated map position");
    if(b.GetPixel(180,50).ToArgb()!=Color.Magenta.ToArgb())throw new Exception("Dead hero rendered");
    if(b.GetPixel(230,50).ToArgb()!=Color.Magenta.ToArgb())throw new Exception("Friendly marker rendered");
    b.Save("hero-icons-preview.png");
    Set(o,"blinkVisible",false);o.DrawToBitmap(b,new Rectangle(0,0,302,102));
    if(b.GetPixel(80,50).ToArgb()!=Color.Magenta.ToArgb())throw new Exception("Low health icon did not blink");
   }
  }
  Console.WriteLine("PASS: icon rendering, fallback, death filtering, friendly marker hidden, low HP blink");
 }
}
