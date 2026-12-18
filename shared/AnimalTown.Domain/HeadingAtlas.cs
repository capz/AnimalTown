namespace AnimalTown;

// ATF3 uses eight IA4 pages. A zero mask keeps the complete font for
// variable headings. Subsets preserve original texture and metric bytes.
public static class HeadingAtlas
{
    public const int Pages=8,PageBytes=TextureAtlasStream.Edge*TextureAtlasStream.Edge;

    public static int Select(byte[] metrics,string title)
    {
        if(title!="Backpack"&&title!="Town map")return 0;
        int pages=0;
        for(int i=0;i<title.Length;i++){
            int at=16+(title[i]-32)*8;
            if(metrics[at+3]==0||metrics[at+4]==0)continue; // Space needs only its advance.
            if(metrics[at]>=Pages)throw new System.IO.IOException("Invalid heading page");
            pages|=1<<metrics[at];
        }
        return pages;
    }

    // Both the disc and ARAM readers upload requested pages in source order.
    public static int Slot(int pages,int page)
    {
        if(pages==0)return page;
        if((pages&(1<<page))==0)return -1;
        return TextureAtlasStream.PageCount(pages&((1<<page)-1));
    }
}
