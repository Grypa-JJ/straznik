package io.github.grypa_jj.decoy;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;

// Answers the question of the tests whether this app has internet: am broadcast -n io.github.grypa_jj.decoy/.Try
public final class Try extends BroadcastReceiver {
    @Override public void onReceive(Context c, Intent i) {
        PendingResult r = goAsync();
        new Thread(() -> {
            String say = "";
            try (Socket s = new Socket()) { s.connect(new InetSocketAddress("8.8.8.8", 53), 3000); say += "connected"; } catch (Exception e) { say += "no connection"; }
            try { InetAddress.getByName("www.example.com"); say += ", name found"; } catch (Exception e) { say += e.getMessage() != null && e.getMessage().contains("No address") ? ", no name" : ", " + e; }
            r.setResultData(say); r.finish();
        }).start();
    }
}
