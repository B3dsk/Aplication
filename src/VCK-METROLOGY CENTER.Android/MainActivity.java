package sk.b3d.vck.dev;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.graphics.pdf.PdfRenderer;
import android.os.*;
import android.text.*;
import android.view.*;
import android.widget.*;
import org.json.*;
import java.util.*;
import java.util.concurrent.*;
import java.io.*;
import java.net.*;
import java.time.*;
import java.time.format.DateTimeFormatter;

public final class MainActivity extends Activity {
    static final int NAVY=0xff071e42, INK=0xff163353, MUTED=0xff516880, BG=0xffeff4fa, BLUE=0xff1057af, WHITE=Color.WHITE;
    static final String[] LABEL={"Všetky","Po termíne","Do 30 dní","Nad 30 dní","Vyradené","Bez termínu"};
    static final int[] TONE={BLUE,0xffac2535,0xff925000,0xff08735b,MUTED,MUTED};
    final ExecutorService worker=Executors.newSingleThreadExecutor();
    LinearLayout root;
    Client client;
    List<JSONObject> items=new ArrayList<>();
    String address="", query="";
    int filter, generation, position;
    boolean detail, connected;
    LocalDate today;
    ListView list;

    int dp(int v){return Math.round(v*getResources().getDisplayMetrics().density);}
    void pad(View v,int x,int y){v.setPadding(dp(x),dp(y),dp(x),dp(y));}
    void box(View v,int color,int radius){
        GradientDrawable bg=new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius)); v.setBackground(bg);
    }
    LinearLayout column(ViewGroup parent){
        LinearLayout l=new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        if(parent!=null)parent.addView(l,-1,-2);
        return l;
    }
    LinearLayout row(ViewGroup parent){
        LinearLayout l=new LinearLayout(this);
        l.setGravity(Gravity.CENTER_VERTICAL); parent.addView(l,-1,-2); return l;
    }
    TextView text(ViewGroup p,String s,int size,int color,boolean bold){
        TextView t=new TextView(this);
        t.setText(s); t.setTextColor(color); t.setTextSize(size);
        if(bold)t.setTypeface(Typeface.DEFAULT_BOLD);
        p.addView(t,-2,-2); return t;
    }
    void grow(View v){v.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));}
    Button button(ViewGroup p,String title,boolean primary,Runnable action){
        Button b=new Button(this);
        b.setAllCaps(false); b.setText(title); b.setTextSize(15);
        b.setMinWidth(0); b.setMinimumWidth(0); b.setMinimumHeight(dp(48));
        b.setTextColor(primary?WHITE:BLUE); b.setElevation(0);
        box(b,primary?BLUE:0xffe1edfc,12); pad(b,14,9);
        b.setOnClickListener(v->action.run()); p.addView(b,-2,-2);
        return b;
    }
    void gap(ViewGroup p,int h){p.addView(new Space(this),1,dp(h));}
    LinearLayout card(LinearLayout p){
        gap(p,12); LinearLayout c=column(p); box(c,WHITE,16); pad(c,16,15); return c;
    }
    EditText input(ViewGroup p,String hint,int kind){
        EditText e=new EditText(this);
        e.setSingleLine(); e.setInputType(kind); e.setHint(hint); e.setTextSize(16);
        e.setHintTextColor(MUTED); e.setTextColor(INK); box(e,0xffeaf0f7,10);
        pad(e,12,12); e.setMinimumHeight(dp(48)); p.addView(e,-1,-2);return e;
    }
    void screen(String sub){
        generation++;
        root.removeAllViews();
        LinearLayout bar=row(root); bar.setBackgroundColor(NAVY); pad(bar,16,12);
        ImageView logo=new ImageView(this); logo.setImageResource(R.drawable.logo);
        bar.addView(logo,dp(44),dp(44));
        LinearLayout title=column(bar);grow(title);pad(title,10,0);
        text(title,"VCK-METROLOGY CENTER",15,WHITE,true);
        text(title,"DEV   /   "+sub,12,0xffa4d6ff,false);
    }
    LinearLayout scroll(){
        ScrollView s=new ScrollView(this); root.addView(s,-1,-1);
        LinearLayout c=column(s); pad(c,16,14);return c;
    }
    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        root=column(null); root.setBackgroundColor(BG);
        root.setFitsSystemWindows(true); getWindow().setStatusBarColor(NAVY);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setContentView(root); address=getPreferences(0).getString("ip",""); login();
    }
    @Override protected void onDestroy(){generation++;worker.shutdownNow();super.onDestroy();}
    @Override public void onBackPressed(){
        if(detail)register(); else if(connected)login(); else finish();
    }
    @Override public void onWindowFocusChanged(boolean focus){
        super.onWindowFocusChanged(focus);
        if(focus && connected && !detail && !LocalDate.now().equals(today))register();
    }
    interface Result<T>{void accept(T result) throws Exception;}
    <T> void load(TextView status, View trigger, Callable<T> work, Result<T> success){
        int id=generation;
        trigger.setEnabled(false);status.setTextColor(MUTED);status.setText("Načítavam…");
        worker.execute(()->{
            try{
                T result=work.call();
                runOnUiThread(()->{
                    if(id!=generation)return;
                    trigger.setEnabled(true);status.setText("");
                    try{success.accept(result);}catch(Exception e){failure(status,trigger,e);}
                });
            }catch(Exception e){runOnUiThread(()->{if(id==generation)failure(status,trigger,e);});}
        });
    }
    void failure(TextView t,View trigger,Exception e){
        trigger.setEnabled(true);t.setTextColor(TONE[1]);
        t.setText(e.getClass()==IOException.class ? e.getMessage() :
                "Údaje sa nepodarilo načítať. Skontroluj adresu, Wi-Fi a DEV server.");
    }
    List<JSONObject> read(Client api)throws Exception{
        JSONArray a=new JSONArray(api.json("instruments"));
        List<JSONObject> data=new ArrayList<>();
        for(int i=0;i<a.length();i++)data.add(a.getJSONObject(i));
        return data;
    }
    void login(){
        client=null;connected=detail=false;items.clear();query="";position=filter=0;list=null;
        screen("Android 0.1.0  •  iba na čítanie");
        LinearLayout body=scroll();gap(body,8);
        text(body,"Pripojenie k evidencii",25,INK,true);gap(body,6);
        text(body,"Na počítači spusti voľbu 2 alebo 3 a potvrď DEV. Mobil aj počítač musia byť v rovnakej súkromnej sieti.",15,MUTED,false);
        LinearLayout c=card(body);
        text(c,"Adresa servera",14,INK,true);gap(c,6);
        EditText ip=input(c,"192.168.1.20:8765",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);
        ip.setText(address);gap(c,14);
        text(c,"Štvormiestny PIN",14,INK,true);gap(c,6);
        EditText pin=input(c,"PIN z okna servera",InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_VARIATION_PASSWORD);
        pin.setFilters(new InputFilter[]{new InputFilter.LengthFilter(4)});
        pin.setSaveEnabled(false);
        TextView status=text(c,"",14,MUTED,false);
        Button connect=button(c,"Pripojiť",true,()->{});connect.getLayoutParams().width=-1;
        connect.setOnClickListener(v->{
            String host=ip.getText().toString().trim();
            try{
                Client api=new Client(host,pin.getText().toString());
                load(status,v,()->{
                    api.authorize(new JSONObject(api.json("pair")).getString("token"));
                    return read(api);
                },data->{
                    address=host;getPreferences(0).edit().putString("ip",host).apply();
                    client=api;items=data;register();
                });
            }catch(IllegalArgumentException ex){status.setTextColor(TONE[1]);status.setText(ex.getMessage());}
        });
        gap(body,16);button(body,"Vyskúšať ukážkové údaje",false,this::demo).getLayoutParams().width=-1;
        gap(body,14);text(body,"Len na vývoj. Prenos HTTP nie je šifrovaný. Použi iba anonymizované údaje.",13,MUTED,false);
    }
    void demo(){
        String[] names={"Digitálne posuvné meradlo","Mikrometer","Tlakomer","Váha","Teplomer","Číselníkový odchýlkomer"};
        int[] days={-8,0,14,76,45,0};
        for(int i=0;i<names.length;i++){
            Map<String,String> m=new HashMap<>();
            m.put("id","M-10"+i);m.put("name",names[i]);m.put("serial","SN-523"+i);
            m.put("department",i%2==0?"Výroba":"Kontrola kvality");
            m.put("due",i==5?"":LocalDate.now().plusDays(days[i]).toString());
            m.put("state",i==4?"retired":i==0?"invalid":"valid");items.add(new JSONObject(m));
        }
        register();
    }
    String val(JSONObject o,String key){return o.isNull(key)?"":o.optString(key);}
    String date(String iso){
        try{return LocalDate.parse(iso).format(DateTimeFormatter.ofPattern("dd.MM.yyyy"));}
        catch(Exception e){return iso.isEmpty()?"Neurčený":iso;}
    }
    int group(JSONObject o){return Client.group(val(o,"state"),val(o,"due"),today);}
    String state(JSONObject o){
        String s=val(o,"state");
        switch(s){
            case "valid":return "Platné";
            case "invalid":return "Neplatné";
            case "restricted":return "Obmedzené použitie";
            case "failed":return "Nevyhovuje – nepoužívať";
            case "in_calibration":return "V kalibrácii";
            case "unreviewed":return "Neoverené";
            case "retired":return "Vyradené";
            default:return s;
        }
    }
    String due(JSONObject o){
        int g=group(o);
        if(g==4||g==5)return LABEL[g];
        String d=val(o,"due");
        return (today.toString().equals(d)?"Dnes":LABEL[g])+"   ·   "+date(d);
    }
    String searchKey(String s){
        return java.text.Normalizer.normalize(s,java.text.Normalizer.Form.NFD)
                .replaceAll("\\p{M}+","").toLowerCase(Locale.ROOT);
    }
    void register(){
        detail=false;connected=true;today=LocalDate.now();
        Client api=client;
        screen(api==null?"Ukážkové údaje":"Server  •  iba na čítanie");
        LinearLayout head=column(root);pad(head,14,6);
        LinearLayout bar=row(head);
        grow(text(bar,"Meradlá",22,INK,true));
        TextView status=text(head,"",13,MUTED,false);
        if(api!=null)button(bar,"Obnoviť",false,()->{}).setOnClickListener(v->
            load(status,v,()->read(api),data->{items=data;position=0;register();}));
        button(bar,api==null?"Ukončiť":"Odpojiť",false,this::login);
        EditText search=input(head,"ID, názov, číslo alebo oddelenie",InputType.TYPE_CLASS_TEXT);
        search.setText(query);
        HorizontalScrollView hs=new HorizontalScrollView(this);
        hs.setHorizontalScrollBarEnabled(false); head.addView(hs,-1,-2);
        LinearLayout chips=row(hs);pad(chips,0,6);
        list=new ListView(this);list.setDivider(new android.graphics.drawable.ColorDrawable(BG));
        list.setDividerHeight(dp(7));pad(list,14,0);
        root.addView(list,new LinearLayout.LayoutParams(-1,0,1));
        ArrayList<JSONObject> visible=new ArrayList<>();
        ArrayList<String> keys=new ArrayList<>();
        int[] counts=new int[LABEL.length];counts[0]=items.size();
        for(JSONObject o:items){
            counts[group(o)]++;
            keys.add(searchKey(val(o,"name")+" "+val(o,"id")+" "+val(o,"serial")+" "+val(o,"department")));
        }
        BaseAdapter adapter=new BaseAdapter(){
            public int getCount(){return visible.size();}
            public Object getItem(int i){return visible.get(i);}
            public long getItemId(int i){return i;}
            public View getView(int i,View view,ViewGroup parent){
                LinearLayout c=(LinearLayout)view;
                if(c==null){
                    c=column(null);box(c,WHITE,14);pad(c,14,12);
                    text(c,"",13,BLUE,true);text(c,"",17,INK,true);text(c,"",14,MUTED,false);text(c,"",14,INK,true);
                }
                JSONObject o=visible.get(i);
                ((TextView)c.getChildAt(0)).setText(val(o,"id")+"   ·   "+val(o,"department"));
                ((TextView)c.getChildAt(1)).setText(val(o,"name"));
                ((TextView)c.getChildAt(2)).setText(state(o)+(val(o,"serial").isEmpty()?"":"   /   "+val(o,"serial")));
                TextView d=(TextView)c.getChildAt(3);d.setText(due(o));d.setTextColor(TONE[group(o)]);
                return c;
            }
        };
        list.setAdapter(adapter);
        list.setOnItemClickListener((p,v,i,id)->{position=list.getFirstVisiblePosition();show(visible.get(i));});
        Runnable apply=()->{
            String key=searchKey(query.trim());visible.clear();
            for(int i=0;i<items.size();i++){
                JSONObject o=items.get(i);
                if((filter==0||group(o)==filter)&&keys.get(i).contains(key))visible.add(o);
            }
            status.setTextColor(MUTED);
            status.setText(visible.isEmpty()?"Žiadne zodpovedajúce meradlá":"Zobrazené "+visible.size()+" z "+items.size());
            adapter.notifyDataSetChanged();
            for(int j=0;j<chips.getChildCount();j++){
                Button b=(Button)chips.getChildAt(j);
                box(b,j==filter?TONE[j]:WHITE,18);b.setTextColor(j==filter?WHITE:TONE[j]);
            }
        };
        for(int i=0;i<LABEL.length;i++){
            int index=i;
            Button b=button(chips,LABEL[i]+"  "+counts[i],false,()->{filter=index;apply.run();list.setSelection(0);});
            ((LinearLayout.LayoutParams)b.getLayoutParams()).rightMargin=dp(6);
        }
        apply.run();list.setSelection(position);
        hs.post(()->hs.scrollTo(chips.getChildAt(filter).getLeft(),0));
        search.addTextChangedListener(new TextWatcher(){
            public void beforeTextChanged(CharSequence s,int a,int b,int c){}
            public void onTextChanged(CharSequence s,int a,int b,int c){query=s.toString();apply.run();list.setSelection(0);}
            public void afterTextChanged(Editable s){}
        });
    }
    void field(LinearLayout p,String label,String value){
        if(!value.isEmpty()){gap(p,9);text(p,label,13,MUTED,false);text(p,value,16,INK,true);}
    }
    void show(JSONObject o){
        detail=true;
        screen(client==null?"Ukážka  /  "+val(o,"id"):val(o,"id"));
        LinearLayout body=scroll();
        button(body,"‹  Meradlá",false,this::register);
        LinearLayout c=card(body);
        text(c,val(o,"name"),22,INK,true);text(c,due(o),16,TONE[group(o)],true);
        field(c,"Metrologický stav",state(o));field(c,"Oddelenie",val(o,"department"));field(c,"Sériové číslo",val(o,"serial"));
        Client api=client;
        if(api==null){field(c,"Zdroj","Ukážkové údaje. Históriu a PDF načítaš po pripojení k serveru.");return;}
        String arg="?asset="+android.net.Uri.encode(val(o,"id"));
        TextView status=text(body,"",14,MUTED,false);
        load(status,c,()->new JSONObject(api.json("detail"+arg)),result->{
            JSONObject fields=result.getJSONObject("fields");
            field(c,"Výrobca",val(fields,"manufacturer"));field(c,"Model",val(fields,"model"));
            field(c,"Rozsah",val(fields,"measurement_range"));field(c,"Interval v mesiacoch",val(fields,"interval_months"));
            field(c,"Číslo certifikátu",val(fields,"certificate_number"));field(c,"Poznámky",val(fields,"notes"));
            LinearLayout docs=card(body);
            TextView note=text(docs,"",14,MUTED,false);
            Button open=button(docs,"Načítať PDF certifikáty",false,()->{});
            open.setOnClickListener(v->load(note,v,()->new JSONArray(api.json("certificates"+arg)),files->{
                open.setVisibility(View.GONE);
                note.setText(files.length()==0?"Bez PDF certifikátov":"PDF certifikáty");
                for(int i=0;i<files.length();i++){
                    JSONObject file=files.getJSONObject(i);
                    long id=file.getLong("id");
                    gap(docs,6);
                    button(docs,val(file,"filename"),false,()->{}).setOnClickListener(b->
                        load(note,b,()->api.fetch("certificates/"+id),this::pdf));
                }
            }));
            JSONArray a=result.getJSONArray("calibrations");
            LinearLayout history=card(body);text(history,"Kalibrácie  ·  "+a.length(),18,INK,true);
            for(int i=0;i<a.length();i++){
                JSONObject event=a.getJSONObject(i);gap(history,12);
                text(history,date(val(event,"date"))+"   "+val(event,"result"),16,INK,true);
                text(history,val(event,"performer")+"   "+val(event,"certificateNumber"),14,MUTED,false);
            }
        });
    }
    void pdf(byte[] data)throws Exception{
        File tmp=File.createTempFile("cert",".pdf",getCacheDir());
        PdfRenderer doc;
        try{
            try(FileOutputStream out=new FileOutputStream(tmp)){out.write(data);}
            ParcelFileDescriptor fd=ParcelFileDescriptor.open(tmp,ParcelFileDescriptor.MODE_READ_ONLY);
            try{doc=new PdfRenderer(fd);}catch(Exception e){fd.close();throw e;}
        }finally{tmp.delete();}
        if(doc.getPageCount()==0){doc.close();throw new IOException("Prázdny dokument.");}
        Dialog dialog=new Dialog(this);
        LinearLayout content=column(null);
        LinearLayout bar=row(content);
        int[] page={0};
        Button prev=button(bar,"‹",false,()->{});
        TextView count=text(bar,"",15,INK,true);grow(count);count.setGravity(Gravity.CENTER);
        Button next=button(bar,"›",false,()->{});
        button(bar,"Zavrieť",false,dialog::dismiss);
        ImageView image=new ImageView(this);image.setBackgroundColor(WHITE);
        content.addView(image,new LinearLayout.LayoutParams(-1,0,1));
        Runnable draw=()->{
            try(PdfRenderer.Page p=doc.openPage(page[0])){
                float scale=2000f/Math.max(p.getWidth(),p.getHeight());
                Bitmap bitmap=Bitmap.createBitmap(Math.max(1,(int)(p.getWidth()*scale)),Math.max(1,(int)(p.getHeight()*scale)),Bitmap.Config.ARGB_8888);
                bitmap.eraseColor(WHITE);p.render(bitmap,null,null,PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY);
                image.setImageBitmap(bitmap);count.setText((page[0]+1)+" / "+doc.getPageCount());
                prev.setEnabled(page[0]>0);next.setEnabled(page[0]+1<doc.getPageCount());
            }catch(RuntimeException e){dialog.dismiss();Toast.makeText(this,"PDF sa nedá zobraziť.",Toast.LENGTH_LONG).show();}
        };
        prev.setOnClickListener(v->{page[0]--;draw.run();});next.setOnClickListener(v->{page[0]++;draw.run();});
        dialog.setContentView(content);dialog.setOnDismissListener(d->doc.close());
        dialog.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        dialog.show();dialog.getWindow().setLayout(-1,-1);draw.run();
    }
}
