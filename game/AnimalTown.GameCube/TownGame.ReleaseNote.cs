using System;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private const float ReleaseHeadingScale=.83f,ReleaseItemIndent=17;
    private string? laidOutMarkdown;
    private ReleaseNoteLayout? releaseNoticeLayout;

    private void PrepareReleaseNoticeLayout()
    {
        string markdown=releasePosts![noticeSelection].Markdown;
        if(laidOutMarkdown!=markdown){releaseNoticeLayout=null;laidOutMarkdown=markdown;}
        releaseNoticeLayout??=new ReleaseNoteLayout(markdown,NoticeBodyWidth,ReleaseItemIndent,
            NoticeBodyScale/1.5f,ReleaseHeadingScale,font.MeasureGlyph,headingFont.MeasureGlyph);
        noticeTotalLines=releaseNoticeLayout.Rows.Length;
    }

    partial void DrawReleaseNoticeLayout(Color32 ink)
    {
        const float bodyScale=NoticeBodyScale/1.5f;
        var rows=releaseNoticeLayout!.Rows;
        float lineHeight=font.LineHeight(bodyScale);
        int end=Math.Min(rows.Length,noticeCursor+noticeLineCount);
        for(int i=noticeCursor;i<end;i++){
            var row=rows[i];
            float y=NoticeBodyTop+(i-noticeCursor)*lineHeight;
            float x=62+(row.Indented?ReleaseItemIndent:0);
            if(row.Bullet)Rounded(64,y+10,4,4,2,ink);
            foreach(var run in row.Runs){
                if(row.Heading)Heading(run.Text,x+run.Offset*ReleaseHeadingScale,y,ink,ReleaseHeadingScale);
                else{
                    float left=x+run.Offset*bodyScale;
                    Text(run.Text,left,y,ink,NoticeBodyScale);
                    if(run.Bold)Text(run.Text,left+.65f,y,ink,NoticeBodyScale);
                }
            }
        }
    }
}
