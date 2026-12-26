using System;
using System.Globalization;
using System.Text.RegularExpressions;
namespace AsterPlot
{
    internal static class ScaleHint
    {
        // Take only unambiguous, whole-sheet scale attributes. A scale in a
        // detail caption is not evidence for the size of the enclosing sheet.
        static readonly Regex Tag=new Regex(
            @"^(比例|出图比例|打印比例|图纸比例|圖紙比例|图幅比例|SCALE|PLOTSCALE|SHEETSCALE|DWGSCALE|DRAWINGSCALE|BL)$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Value=new Regex(
            @"^\s*(?:(?:比例|SCALE)\s*[:：]?\s*)?(?:1\s*[:：∶比/]\s*)?([0-9]+(?:\.[0-9]+)?)\s*$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // Numeric values match the DWG INSUNITS enumeration in both target hosts.
        internal static double MmPerUnit(int unit){
            switch(unit){
                case 1:return 25.4; case 2:return 304.8; case 3:return 1609344;
                case 5:return 10; case 6:return 1000; case 7:return 1000000;
                case 8:return 0.0000254; case 9:return 0.0254; case 10:return 914.4;
                case 11:return 1e-7; case 12:return 1e-6; case 13:return 0.001;
                case 14:return 100; case 15:return 10000; case 16:return 100000;
                case 21:return 1200000.0/3937;
                case 0:case 4:return 1; // Unitless architectural drawings are assumed to use mm.
                default:return 0; // Preserve candidates if the unit system is unsupported.
            }
        }
        internal static double Attribute(string key,string text){
            if(!Tag.IsMatch(key??""))return 0;
            Match m=Value.Match(text??"");
            double n;
            return m.Success&&Double.TryParse(m.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n)&&n>0&&n<=1000000?n:0;
        }
        internal static double Resolve(double ratio,double scaleX,double scaleY){
            if(ratio>0)return ratio;
            double x=Math.Abs(scaleX), y=Math.Abs(scaleY);
            return x>0&&x<=1000000&&Math.Abs(x-y)<=x*1e-6?x:0;
        }
    }
}