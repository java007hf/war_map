// Compile with /platform:x86 /main:AddressSmoke together with War3FriendlyOverlay.cs.
// Enable IMAGE_FILE_LARGE_ADDRESS_AWARE (PE characteristics 0x20) on the test exe
// so this regression test can allocate and discover its fixture at 0x90000000.
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections.Generic;
class AddressSmoke {
 [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
 [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address,UIntPtr size,uint type,uint protect);
 [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr address,UIntPtr size,uint type);
 [STAThread] static void Main(){
  var flags=BindingFlags.Static|BindingFlags.NonPublic;
  var address=typeof(Overlay).GetMethod("RemoteAddress",flags);
  foreach(long value in new[]{0x10000L,0x7fffffffL,0x80000000L,0x90000000L,0xffffffffL}){
   var pointer=(IntPtr)address.Invoke(null,new object[]{value});
   if(unchecked((uint)pointer.ToInt32())!=(uint)value) throw new Exception("Address bits changed");
  }
  foreach(long value in new[]{-1L,0x100000000L}){
   try{address.Invoke(null,new object[]{value});throw new Exception("Invalid address accepted");}
   catch(TargetInvocationException error){if(!(error.InnerException is ArgumentOutOfRangeException)) throw;}
  }
  var target=(IntPtr)address.Invoke(null,new object[]{0x90000000L});
  var memory=VirtualAlloc(target,(UIntPtr)4096,0x3000,4);
  if(memory!=target)throw new Exception("Run x86 test with LARGEADDRESSAWARE enabled");
  try{
   Marshal.WriteInt32(memory,unchecked((int)0x12345678u));
   typeof(Overlay).GetField("h",flags).SetValue(null,GetCurrentProcess());
   var read=(byte[])typeof(Overlay).GetMethod("Read",flags).Invoke(null,new object[]{0x90000000L,4});
   if(BitConverter.ToUInt32(read,0)!=0x12345678u)throw new Exception("High address read failed");
   using(var overlay=new Overlay(new[]{0,0,300,100,0,0,300,100,300,100})){
    var found=new HashSet<uint>();
    typeof(Overlay).GetMethod("CheckPrivateRegions",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(overlay,
     new object[]{new HashSet<uint>{0x12345678u},new HashSet<uint>(),0L,0L,new Action<uint>(p=>found.Add(p)),false});
    if(!found.Contains(0x90000000u))throw new Exception("Scanner skipped high address unit");
   }
  }finally{VirtualFree(memory,UIntPtr.Zero,0x8000);}
  Console.WriteLine("PASS: 32-bit boundaries, invalid addresses, native read and full discovery above 2GB");
 }
}
