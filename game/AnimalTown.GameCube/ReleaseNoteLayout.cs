using System;
using System.Text;

internal sealed class ReleaseNoteLayout
{
    internal readonly struct TextRun
    {
        internal readonly string Text;
        internal readonly float Offset;
        internal readonly bool Bold;

        internal TextRun(string text,float offset,bool bold)
        {Text=text;Offset=offset;Bold=bold;}
    }

    internal sealed class Row
    {
        internal readonly TextRun[] Runs;
        internal readonly bool Heading,Indented,Bullet;

        internal Row(TextRun[] runs,bool heading,bool indented,bool bullet)
        {Runs=runs;Heading=heading;Indented=indented;Bullet=bullet;}
    }

    internal readonly Row[] Rows;

    internal ReleaseNoteLayout(string markdown,float width,float indent,float bodyScale,float headingScale,
                               Func<char,float> bodyAdvance,Func<char,float> headingAdvance)
    {
        var bodyPages=new TextPages((width-1)/bodyScale,bodyAdvance);
        var itemPages=new TextPages((width-indent-1)/bodyScale,bodyAdvance);
        var headingPages=new TextPages(width/headingScale,headingAdvance);
        var rows=new Row[16];
        int rowCount=0;
        foreach(string block in markdown.Split('\n')){
            int hashes=0;
            while(hashes<block.Length&&block[hashes]=='#')hashes++;
            bool heading=hashes>0&&hashes<=6&&hashes<block.Length&&block[hashes]==' ';
            bool item=block.Length>1&&block[1]==' '&&(block[0]=='-'||block[0]=='*'||block[0]=='+');
            int prefix=heading?hashes+1:item?2:0;
            string text=ReadInline(block,prefix,out var bold);

            var pages=heading?headingPages:item?itemPages:bodyPages;
            var advance=heading?headingAdvance:bodyAdvance;
            pages.Set(text);
            int sourceAt=0;
            bool first=true;
            foreach(string line in pages.Wrapped.Split('\n')){
                // Wrapping only inserts line breaks and drops their preceding spaces.
                int start=text.IndexOf(line,sourceAt,StringComparison.Ordinal);
                if(rowCount==rows.Length){
                    var expanded=new Row[rows.Length*2];
                    Array.Copy(rows,expanded,rowCount);
                    rows=expanded;
                }
                rows[rowCount++]=new Row(MakeRuns(line,bold,start,advance),heading,item,item&&first);
                if(start>=0)sourceAt=start+line.Length;
                first=false;
            }
        }
        Rows=new Row[rowCount];
        Array.Copy(rows,Rows,rowCount);
    }

    private static string ReadInline(string block,int start,out bool[] bold)
    {
        var text=new StringBuilder(block.Length-start);
        bold=new bool[block.Length-start];
        int at=start;
        while(at<block.Length){
            int open=block.IndexOf("**",at,StringComparison.Ordinal);
            if(open<0){text.Append(block,at,block.Length-at);break;}
            int close=block.IndexOf("**",open+2,StringComparison.Ordinal);
            if(close<=open+2){
                text.Append(block,at,open+2-at);
                at=open+2;
                continue;
            }
            text.Append(block,at,open-at);
            for(int i=open+2;i<close;i++){
                bold[text.Length]=true;
                text.Append(block[i]);
            }
            at=close+2;
        }
        return text.ToString();
    }

    private static TextRun[] MakeRuns(string row,bool[] bold,int sourceAt,Func<char,float> advance)
    {
        int runCount=row.Length==0?0:1;
        if(sourceAt>=0){
            for(int i=1;i<row.Length;i++){
                if(bold[sourceAt+i-1]!=bold[sourceAt+i])runCount++;
            }
        }
        var runs=new TextRun[runCount];
        float offset=0;
        for(int start=0,run=0;run<runCount;run++){
            bool emphasis=sourceAt>=0&&bold[sourceAt+start];
            int end=start+1;
            while(end<row.Length&&(sourceAt>=0&&bold[sourceAt+end])==emphasis)end++;
            runs[run]=new TextRun(row.Substring(start,end-start),offset,emphasis);
            for(int i=start;i<end;i++)offset+=advance(row[i]);
            start=end;
        }
        return runs;
    }
}
