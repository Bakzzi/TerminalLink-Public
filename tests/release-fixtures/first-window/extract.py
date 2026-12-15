"""Run production tab controls and catalog selection on a JVM without an Android device."""
from pathlib import Path
import sys
from xml.etree import ElementTree

root, out = map(Path, sys.argv[1:3])
src = root / "android/src/com/terminallink/remote"
activity = (src / "MainActivity.java").read_text(encoding="utf8")
service = (src / "LinkService.java").read_text(encoding="utf8")

def section(text, first, last):
    start = text.index(first)
    return text[start:text.index(last, start)]

views = (src / "TransferViews.java").read_text(encoding="utf8")
styles = ElementTree.parse(root / "android/res/values/toolbar_menu.xml")
toolbar = styles.find("style[@name='ToolbarMenu']")
for attr in ("listPreferredItemHeightSmall", "listPreferredItemHeight"):
    assert toolbar.find(f"item[@name='android:{attr}']").text == "32dp"
assert "TransferViews.tabRowHeight(activity)" in (src / "UnreadTabs.java").read_text(encoding="utf8")
assert activity.count("dp(TransferViews.SELECTOR_INSET)") == 2
for filename in ("ReadingView.java", "CodexControls.java"):
    assert "TransferViews.toolbarMenu(" in (src / filename).read_text(encoding="utf8")

(out / "FleetWatch.java").write_bytes((src / "FleetWatch.java").read_bytes())
fixture = Path(__file__).with_name("FirstWindowJvm.java").read_text(encoding="utf8")
history = (src / "HistoryPages.java").read_text(encoding="utf8")
for marker, body in {
    "VIEW": "static class HistoryPages {" + section(history, " static final class Selection {", " static JSONObject copy(") + "}"
            + "Object pendingHistory;" + section(service, " private JSONObject historyBase;", " long firstUnreadInWindow("),
    "HEIGHT": section(views, " static boolean useCompactRows(", " static android.widget.PopupMenu toolbarMenu(")
              + section(views, " static final int SELECTOR_INSET=", " static boolean compactMenu("),
    "CONTROLS": section(activity, " boolean firstWindow()", " void submitDraft()") + section(activity, " void updateHeader()", " void applyChrome()"),
    "RESET": section(activity, '  if(type.equals("ready")||type.equals("connecting"))', '  if(type.equals("connecting"))'),
    "CATALOG": section(activity, '  else if(type.equals("windows"))', '  }else if(type.equals("terminalText"))'),
    "SELECTION": section(service, '   JSONArray windows=j.optJSONArray("windows");', '   requestCompletions.retain(allowed)'),
    "PENDING": section(service, '  if((type.equals("terminalCreated")', '  if(type.startsWith("update"))'),
    "START": section(service, '  if(j.optString("op").equals("createTerminal"))', '  if(j.optString("op").equals("select"))'),
}.items():
    fixture = fixture.replace("/* "+marker+" */", body)
(out / "FirstWindowJvm.java").write_text(fixture, encoding="utf8")
