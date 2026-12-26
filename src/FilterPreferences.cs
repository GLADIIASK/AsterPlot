using System;
using System.Globalization;
using System.IO;
using System.Text;
namespace AsterPlot
{
    // Just the model recognition threshold is remembered. No CAD variables,
    // drawings, installed files, or current print settings are touched.
    internal sealed class FilterPreferences
    {
        readonly string path;
        internal const decimal Maximum=1000000;
        internal static FilterPreferences ForUser(){
            string home=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new FilterPreferences(BatchRules.IsBlank(home)||!Path.IsPathRooted(home)?null:
                Path.Combine(Path.Combine(home,"AsterPlot"),"minimum-scale.txt"));
        }
        internal FilterPreferences(string file){path=file;}
        internal double Load(){
            try{
                decimal n;
                if(!String.IsNullOrEmpty(path)&&File.Exists(path)&&new FileInfo(path).Length<=64&&
                    Decimal.TryParse(File.ReadAllText(path,Encoding.UTF8).Trim(),NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,out n)&&n>=0&&n<=Maximum&&n==Math.Round(n,3))
                    return (double)n;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
            return BatchPlan.DefaultMinimum;
        }
        internal void Save(decimal value){
            if(value<0||value>Maximum||value!=Math.Round(value,3))throw new ArgumentOutOfRangeException("value");
            if(String.IsNullOrEmpty(path))throw new IOException("找不到本机用户设置目录。");
            string dir=Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            string temp=Path.Combine(dir,".minimum-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try{
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;
                    var bytes=Encoding.ASCII.GetBytes(value.ToString("0.###",CultureInfo.InvariantCulture));
                    file.Write(bytes,0,bytes.Length);
                }
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                created=false;
            }finally{
                if(created)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
