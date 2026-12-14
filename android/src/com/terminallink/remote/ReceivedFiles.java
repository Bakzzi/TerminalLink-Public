package com.terminallink.remote;

import android.content.ContentResolver;
import android.content.ContentUris;
import android.content.Context;
import android.content.SharedPreferences;
import android.database.Cursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.MediaStore;
import android.provider.MediaStore.MediaColumns;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.Map;

final class ReceivedFiles {
    private static final String PREFS = "received_files_v1";
    private static final Uri DOWNLOADS = MediaStore.Downloads.EXTERNAL_CONTENT_URI;
    private static final String[] COLUMNS = {
            MediaColumns._ID, MediaColumns.OWNER_PACKAGE_NAME,
            MediaColumns.IS_PENDING, MediaColumns.IS_TRASHED, MediaColumns.SIZE,
            MediaColumns.VOLUME_NAME, MediaColumns.DATE_ADDED,
            MediaColumns.GENERATION_ADDED
    };

    private ReceivedFiles() {}

    private static SharedPreferences prefs(Context ctx) {
        return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    private static String key(JSONObject item) throws JSONException {
        String id = item.getString("id");
        String digest = item.getString("sha256");
        if (!id.matches("[0-9a-f]{32}") || !digest.matches("[0-9A-F]{64}")) {
            return null;
        }
        return id + ":" + digest;
    }

    private static String identity(Context ctx, Uri uri, long size) throws Exception {
        if (uri == null || size < 0) return null;
        long id = ContentUris.parseId(uri);
        // The provider may return a primary-volume URI after inserting into external.
        if (id < 0 || !(ContentUris.withAppendedId(DOWNLOADS, id).equals(uri)
                || ContentUris.withAppendedId(MediaStore.Downloads.getContentUri(
                        MediaStore.VOLUME_EXTERNAL_PRIMARY), id).equals(uri))) return null;

        ContentResolver resolver = ctx.getContentResolver();
        StringBuilder stamp = new StringBuilder();
        try (Cursor c = resolver.query(uri, COLUMNS, null, null, null)) {
            if (c == null || !c.moveToFirst() || c.isNull(0) || c.getLong(0) != id
                    || !ctx.getPackageName().equals(c.getString(1))
                    || c.isNull(2) || c.getInt(2) != 0
                    || c.isNull(3) || c.getInt(3) != 0
                    || c.isNull(4) || c.getLong(4) != size) {
                return null;
            }
            // Media scanning may update modification metadata immediately after publish.
            if (c.isNull(6) && c.isNull(7)) return null;
            stamp.append(c.getString(5)).append(':').append(c.isNull(7)
                    ? "added:" + c.getLong(6) : "generation:" + c.getLong(7));
        }
        try (ParcelFileDescriptor fd = resolver.openFileDescriptor(uri, "r")) {
            if (fd == null || !fd.getFileDescriptor().valid()) return null;
            long actualSize = fd.getStatSize();
            if (actualSize >= 0 && actualSize != size) return null;
        }
        return stamp.toString();
    }

    static synchronized void remember(Context ctx, JSONObject item, Uri uri) {
        try {
            String key = key(item);
            long expires = item.getLong("expires");
            if (key == null || expires <= System.currentTimeMillis()) return;
            long size = item.getLong("size");
            String stamp = null;
            for (int attempt=0; attempt<3 && stamp==null; attempt++) {
                if (attempt>0) Thread.sleep(80L*attempt);
                stamp=identity(ctx, uri, size);
            }
            if (stamp == null) return;
            JSONObject entry = new JSONObject()
                    .put("uri", uri.toString())
                    .put("size", size)
                    .put("expires", expires)
                    .put("identity", stamp);
            prefs(ctx).edit().putString(key, entry.toString()).commit();
        } catch (Exception ignored) {
            // The published download remains usable without an index entry.
        }
    }

    public static synchronized Uri find(Context ctx, JSONObject item) {
        try {
            String key = key(item);
            long now = System.currentTimeMillis();
            if (key == null || item.getLong("expires") <= now) return null;
            String raw = prefs(ctx).getString(key, null);
            if (raw == null) return null;
            JSONObject entry = new JSONObject(raw);
            long size = item.getLong("size");
            if (entry.getLong("expires") <= now || entry.getLong("size") != size) return null;
            Uri uri = Uri.parse(entry.getString("uri"));
            return entry.getString("identity").equals(identity(ctx, uri, size)) ? uri : null;
        } catch (Exception ignored) {
            // Keep the entry so a transient MediaStore failure can be retried.
            return null;
        }
    }

    public static synchronized void prune(Context ctx) {
        try {
            SharedPreferences index = prefs(ctx);
            SharedPreferences.Editor editor = index.edit();
            long now = System.currentTimeMillis();
            for (Map.Entry<String, ?> entry : index.getAll().entrySet()) {
                Object value = entry.getValue();
                try {
                    if (value instanceof String
                            && new JSONObject((String) value).getLong("expires") > now) {
                        continue;
                    }
                } catch (JSONException ignored) {
                    // Malformed private index entries cannot be reused.
                }
                editor.remove(entry.getKey());
            }
            editor.apply();
        } catch (Exception ignored) {
            // Cleanup is best effort and never touches downloaded files.
        }
    }
}
