namespace AnimalTown;

// ATF3 uses eight IA4 pages. A zero mask keeps the complete font for
// variable headings. Subsets preserve original texture and metric bytes.
public static class HeadingAtlas
{
    public const int Pages=8,PageBytes=TextureAtlasStream.Edge*TextureAtlasStream.Edge;
    public const string Map="Town map",SaveQuit="Save & Quit?";
    public static readonly string[] Tabs={"Backpack","Jobs","Catalog","Home","Post office","Settings","Debug / testing"};

    // Keep the entire tab strip in one lease. Switching away from Backpack
    // must not synchronously reload the full font on the input frame.
    public static int MenuPages(byte[] metrics)
    {
        int pages=Select(metrics,Map)|Select(metrics,SaveQuit);
        for(int i=0;i<Tabs.Length;i++)pages|=Select(metrics,Tabs[i]);
        return pages;
    }

    private static int Select(byte[] metrics,string title)
    {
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
