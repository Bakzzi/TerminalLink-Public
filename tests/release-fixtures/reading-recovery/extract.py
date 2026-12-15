from pathlib import Path
import sys, shutil

root, out = map(Path, sys.argv[1:3])
out.mkdir(parents=True, exist_ok=True)
android = root/'android/src/com/terminallink/remote'
source = (android/'ReadingView.java').read_text(encoding='utf-8')
fields = source[source.index(' String terminalText='):source.index(' boolean readScheduled;')]
ack = source[source.index(' void acknowledgeVisible()'):source.index(' int fontSp;')]
mode = source[source.index(' void selectMode('):source.index(' void font(')]
update = source[source.index(' void retryConversation('):source.index(' @Override protected void onAttachedToWindow()')]
tables = (android/'TableTranscript.java').read_text(encoding='utf-8')
table_methods = tables[tables.index(' boolean active()'):tables.index(' TextView text(')]
table_row = tables[tables.index(' final class Row {'):tables.index(' // Only nearby tables')]
event_stream = (android/'EventStream.java').read_text(encoding='utf-8')
event_merge = event_stream[event_stream.index(' static JSONObject merge('):event_stream.rfind('\n}')]
support = (root/'tests/release-fixtures/reading-recovery/ReadingJvm.java').read_text(encoding='utf-8')
for marker, code in {
    'READING_FIELDS':fields, 'READING_METHODS':ack+mode+update,
    'TABLE_METHODS':table_methods+table_row, 'EVENT_MERGE':event_merge,
}.items():
    support = support.replace('/* '+marker+' */', code)
(out/'ReadingJvm.java').write_text(support, encoding='utf-8')
for name in ('ConversationStatus','TranscriptWindow','ChatCommands','MarkdownTables','PrintedTables','HistoryPages','ConversationChunks'):
    shutil.copyfile(android/(name+'.java'), out/(name+'.java'))
(out/'Base64.java').write_text('''package android.util;
public final class Base64 {
 public static final int NO_WRAP=2;
 public static byte[] decode(String data,int flags){return java.util.Base64.getDecoder().decode(data);}
}
''',encoding='utf-8')
