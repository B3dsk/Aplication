package sk.b3d.vck.dev;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.regex.*;

final class Client {
    final String base;
    private String secret;
    Client(String input, String pin) {
        Matcher m = Pattern.compile("(?:http://)?([0-9]{1,3}(?:[.][0-9]{1,3}){3})(?::8765)?/?").matcher(input.trim());
        if (!m.matches() || !privateIP(m.group(1)))
            throw new IllegalArgumentException("Zadaj súkromnú IPv4 adresu z okna servera, napr. 192.168.1.20:8765.");
        if (!pin.matches("[0-9]{4}")) throw new IllegalArgumentException("PIN musí mať štyri číslice.");
        base = "http://" + m.group(1) + ":8765/v1/";
        secret = pin;
    }

    private static boolean privateIP(String ip) {
        String[] parts = ip.split("[.]");
        for (String p : parts)
            if ((p.length()>1 && p.startsWith("0")) || Integer.parseInt(p)>255) return false;
        int n = Integer.parseInt(parts[1]);
        return ip.startsWith("10.") || ip.startsWith("192.168.") || (ip.startsWith("172.") && n>=16 && n<=31);
    }

    static int group(String state, String due, LocalDate today) {
        if ("retired".equals(state)) return 4;
        try {
            long days = ChronoUnit.DAYS.between(today, LocalDate.parse(due));
            return days<0 ? 1 : days<=30 ? 2 : 3;
        } catch (java.time.DateTimeException e) { return 5; }
    }

    void authorize(String token) throws IOException {
        if (!token.matches("[0-9A-Fa-f]{32}")) throw new IOException("Neplatná odpoveď servera.");
        secret = token;
    }

    String json(String path) throws IOException {
        return new String(fetch(path), StandardCharsets.UTF_8);
    }

    byte[] fetch(String path) throws IOException {
        HttpURLConnection c = (HttpURLConnection)new URL(base + path).openConnection(Proxy.NO_PROXY);
        try {
            c.setConnectTimeout(6000);
            c.setReadTimeout(18000);
            c.setInstanceFollowRedirects(false);
            c.setUseCaches(false);
            c.setRequestProperty("Authorization", "Bearer " + secret);
            boolean pairing = path.equals("pair");
            if (pairing) {
                c.setRequestMethod("POST");
                c.setDoOutput(true);
                c.setFixedLengthStreamingMode(0);
                c.getOutputStream().close();
            }
            int code = c.getResponseCode();
            if (code==401) throw new IOException(pairing?"Nesprávny PIN. Skontroluj okno servera.":"Spojenie vypršalo. Odpoj sa a zadaj nový PIN.");
            if (code==429) throw new IOException("Priveľa pokusov. Reštartuj DEV server.");
            if (code!=200) throw new IOException("Server vrátil chybu HTTP " + code);
            try (InputStream in=c.getInputStream(); ByteArrayOutputStream out=new ByteArrayOutputStream()) {
                byte[] buf = new byte[16384];
                for(int n;(n=in.read(buf))!=-1;) {
                    if(out.size()+n>20971520) throw new IOException("Súbor presahuje 20 MB.");
                    out.write(buf,0,n);
                }
                return out.toByteArray();
            }
        } finally { c.disconnect(); }
    }
}
