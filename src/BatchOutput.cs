using System;
using System.Collections.Generic;
using System.IO;
namespace AsterPlot
{
    // Keep driver output private until page size, direction, merge and bookmarks pass.
    internal sealed class BatchOutput
    {
        readonly string[] pages, finals, names;
        readonly string target,folder;
        readonly bool single,keep;
        readonly OutputApproval approval;
        readonly double[] widths,heights;
        public readonly bool[] Crop;
        internal readonly string DirectoryPath;
        internal bool Leftovers;
        internal string Page(int index){return pages[index];}
        internal BatchOutput(List<Sheet> items,string dest,bool retain,bool separate,OutputApproval selected=null){
            single=separate;keep=retain||single;
            folder=single?dest:Path.GetDirectoryName(dest);
            approval=OutputApproval.Bind(items,dest,keep,single,selected);
            target=approval.Target;
            names=items.ConvertAll(s=>s.Title).ToArray();
            finals=approval.Pages;
            DirectoryPath=Path.Combine(folder,"AsterPlot-"+Guid.NewGuid().ToString("N"));
            if(DirectoryPath.Length>226||Directory.Exists(DirectoryPath)||File.Exists(DirectoryPath))
                throw new IOException("暂存路径不可用，请选择更短的输出目录。");
            pages=new string[items.Count];Crop=new bool[items.Count];
            widths=new double[items.Count];heights=new double[items.Count];
            for(int i=0;i<pages.Length;i++){
                pages[i]=Path.Combine(DirectoryPath,(i+1).ToString("0000")+".pdf");
                widths[i]=items[i].PaperWidth;heights[i]=items[i].PaperHeight;
            }
            Directory.CreateDirectory(DirectoryPath);
        }
        internal Action<PrintStage> OnStage;
        void Notify(PrintStage stage){
            if(OnStage!=null)OnStage(stage);
        }
        internal string Publish(){
            Notify(PrintStage.Checking);
            Merge.ValidatePages(pages,widths,heights,Crop);
            string book=Path.Combine(DirectoryPath,"combined.pdf");
            if(!single){
                Notify(PrintStage.Merging);
                Merge.Combine(pages,book,names);
            }
            Notify(PrintStage.Saving);
            // Recheck the whole set before publishing the first verified page.
            approval.Verify(true);
            var backups=new List<string>();
            if(keep){
                for(int i=0;i<pages.Length;i++){
                    try{approval.Publish(pages[i],finals[i],backups);}
                    catch(Exception ex){if(!(ex is IOException||ex is UnauthorizedAccessException))throw;throw new IOException("已发布 "+i+" 张分图至 "+folder+"，第 "+(i+1)+" 张发布失败，其余文件保留在本批暂存目录。\n"+ex.Message,ex);}
                }
            }
            if(!single){
                try{approval.Publish(book,target,backups);}
                catch(Exception ex){
                    if(!(ex is IOException || ex is UnauthorizedAccessException))throw;
                    throw new IOException((keep?"已另存 "+pages.Length+" 张分图至 "+folder+"。\n":"")+
                        "合并文件发布失败，已核验的图册保留在 "+book+"\n"+ex.Message,ex);
                }
            }
            try{
                foreach(string backup in backups)File.Delete(backup);
                if(!keep)foreach(string p in pages)File.Delete(p);
                Directory.Delete(DirectoryPath,false);
            }catch(IOException){Leftovers=true;}
             catch(UnauthorizedAccessException){Leftovers=true;}
            return target;
        }
    }
}