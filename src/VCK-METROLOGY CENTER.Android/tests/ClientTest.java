package sk.b3d.vck.dev;
import java.time.LocalDate;
public class ClientTest {
    public static void main(String[] args) throws Exception {
        for(String bad:new String[]{"localhost","8.8.8.8","192.168.10.1:99","172.32.0.5","10.0.0.300","10.0.0.1@evil.com","10.0.0.1/other","010.0.0.1"}){
            try { new Client(bad,"1234"); throw new AssertionError(bad); }
            catch(IllegalArgumentException expected){}
        }
        assert new Client("http://192.168.1.1:8765/","0012").base.equals("http://192.168.1.1:8765/v1/");
        LocalDate today=LocalDate.of(2026,1,1);
        assert Client.group("valid","2025-12-31",today)==1;
        assert Client.group("valid","2026-01-01",today)==2;
        assert Client.group("valid","2026-01-31",today)==2;
        assert Client.group("valid","2026-02-01",today)==3;
        assert Client.group("retired","2025-12-31",today)==4;
        assert Client.group("valid","",today)==5;
        if(args.length>0){
            Client c=new Client(args[0],args[1]);
            String token=c.json("pair").split("\"")[3];
            c.authorize(token);
            assert c.json("instruments").contains("TEST-01");
            assert c.json("detail?asset=TEST-01").contains("calibrations");
            assert c.json("certificates?asset=TEST-01").contains("test.pdf");
            assert c.fetch("certificates/1")[0]=='%';
        }
        System.out.println("Client tests passed");
    }
}
