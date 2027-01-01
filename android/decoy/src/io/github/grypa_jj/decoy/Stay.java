package io.github.grypa_jj.decoy;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;
import android.os.IBinder;

// Lets Shoot keep the camera when the screen goes dark. Android takes it away from apps without such a service.
public final class Stay extends Service {
    @Override public IBinder onBind(Intent i) { return null; }
    @Override public int onStartCommand(Intent i, int flags, int id) {
        getSystemService(NotificationManager.class).createNotificationChannel(new NotificationChannel("stay", "stay", NotificationManager.IMPORTANCE_LOW));
        startForeground(1, new Notification.Builder(this, "stay").setSmallIcon(android.R.drawable.ic_menu_camera).build());
        return START_NOT_STICKY;
    }
}
