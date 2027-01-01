package io.github.grypa_jj.decoy;

import android.app.Activity;
import android.content.Intent;
import android.hardware.camera2.CameraDevice;
import android.hardware.camera2.CameraManager;
import android.os.Bundle;
import android.os.Handler;

// Holds the camera of the emulator open for a while and takes no picture: am start -n io.github.grypa_jj.decoy/.Shoot --ei seconds 5 --ez stay true
public final class Shoot extends Activity {
    @Override protected void onCreate(Bundle b) {
        super.onCreate(b); final int seconds = getIntent().getIntExtra("seconds", 5); Handler h = new Handler();
        if (getIntent().getBooleanExtra("stay", false)) startForegroundService(new Intent(this, Stay.class));
        try {
            CameraManager m = getSystemService(CameraManager.class);
            m.openCamera(m.getCameraIdList()[0], new CameraDevice.StateCallback() {
                @Override public void onOpened(CameraDevice d) { h.postDelayed(() -> { d.close(); finish(); }, seconds * 1000L); }
                @Override public void onDisconnected(CameraDevice d) { d.close(); finish(); }
                @Override public void onError(CameraDevice d, int e) { d.close(); finish(); }
            }, h);
        } catch (Exception e) { finish(); }
    }
}
