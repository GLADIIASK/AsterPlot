using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace AsterPlot
{
    // One user's choice for one print request. A new name can only be created
    // with Move. Only a specific PDF that was listed and confirmed may be replaced.
    internal sealed class OutputApproval
    {
        internal readonly string Target;
        internal readonly string[] Pages;
        readonly bool single;
        readonly Dictionary<string,Original> existing=new Dictionary<string,Original>(StringComparer.OrdinalIgnoreCase);

        sealed class Original
        {
            readonly long size;
            readonly DateTime modified,created;
            readonly string digest;

            internal Original(string path){
                var info=new FileInfo(path);
                size=info.Length;modified=info.LastWriteTimeUtc;created=info.CreationTimeUtc;
                digest=Fingerprint(path);
                Check(path,false);
            }
            static string Fingerprint(string path){
                try{
                    using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(file));
                }catch(IOException ex){throw new IOException("无法读取原 PDF。请关闭占用文件的程序或另存为其他名称。\n"+path,ex);}
            }
            internal void Check(string path,bool contents){
                var info=new FileInfo(path);
                if(!info.Exists||size!=info.Length||modified!=info.LastWriteTimeUtc||created!=info.CreationTimeUtc||
                   (contents&&digest!=Fingerprint(path)))throw Changed(path);
            }
        }
        static IOException Changed(string path){
            return new IOException("保存目标已发生变化，请重新选择文件并确认。\n"+path);
        }
        static bool Exists(string path){
            FileAttributes flags;
            try{flags=File.GetAttributes(path);}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
            if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)
                throw new IOException("目标是目录、链接或只读文件，请另选名称。\n"+path);
            return true;
        }
        OutputApproval(List<Sheet> items,string dest,bool keep,bool separate,bool selecting){
            single=separate;
            string folder=single?dest:Path.GetDirectoryName(dest);
            Target=BatchPlan.ResolveOutput(items,folder,single?"":Path.GetFileName(dest),single,keep,selecting,out Pages);
            if(!single&&!String.Equals(Target,Path.GetFullPath(dest),StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请指定完整的 .pdf 路径。");
        }
        IEnumerable<string> Files(){
            if(!single)yield return Target;
            foreach(string page in Pages)yield return page;
        }
        internal static OutputApproval Select(List<Sheet> items,string dest,bool keep,bool single,Func<string[],bool> confirm){
            if(confirm==null)throw new ArgumentNullException("confirm");
            var choice=new OutputApproval(items,dest,keep,single,true);
            var names=new List<string>();
            foreach(string path in choice.Files()){
                if(!Exists(path))continue;
                choice.existing.Add(path,new Original(path));
                names.Add(path);
            }
            if(names.Count>0&&!confirm(names.ToArray()))return null;
            return choice;
        }
        // Rebuild the exact list after CAD dequeues the command, without granting
        // any new permissions. Self-tests and legacy callers remain create-only.
        internal static OutputApproval Bind(List<Sheet> items,string dest,bool keep,bool single,OutputApproval choice){
            var plan=new OutputApproval(items,dest,keep,single,choice!=null);
            if(choice==null)return plan;
            if(choice.single!=single||!String.Equals(plan.Target,choice.Target,StringComparison.OrdinalIgnoreCase)||
                plan.Pages.Length!=choice.Pages.Length)throw Changed(dest);
            for(int i=0;i<plan.Pages.Length;i++)
                if(!String.Equals(plan.Pages[i],choice.Pages[i],StringComparison.OrdinalIgnoreCase))throw Changed(plan.Pages[i]);
            choice.Verify(false);
            return choice;
        }
        bool Check(string path,bool contents){
            Original old;
            bool replace=existing.TryGetValue(path,out old);
            if(Exists(path)!=replace)throw Changed(path);
            if(replace)old.Check(path,contents);
            return replace;
        }
        internal void Verify(bool contents){
            foreach(string path in Files())Check(path,contents);
        }
        // The backup lives in the private job directory until the entire batch
        // succeeds. No Delete(target) fallback on locked or unsupported volumes.
        internal void Publish(string source,string target,List<string> backups){
            if(!Check(target,Pages.Length+(single?0:1)>1)){File.Move(source,target);return;}
            string backup=Path.Combine(Path.GetDirectoryName(source),"original-"+Path.GetFileName(source));
            try{File.Replace(source,target,backup);}
            catch(IOException ex){
                throw new IOException("无法替换原 PDF，请关闭占用它的阅读器或改名另存。\n"+target+"\n"+ex.Message,ex);
            }
            backups.Add(backup);
        }
    }
}