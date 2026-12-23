namespace DJCat.Core.Home;

/// <summary>图标库里的图标。由 <c>tools/make_icons.py</c> 生成，不要手改；图形在 <c>Assets/icons.ttf</c>。</summary>
public static class IconLibrary
{
    public const string Fallback = "APPLICATION";

    /// <summary>按 U+E000 起的顺序。</summary>
    public static readonly string[] Names =
    [
        "UP", "ADD", "BUS", "CAR", "CUT", "IOT", "PIN", "TAG",
        "VPN", "CAFE", "CHAT", "COPY", "CODE", "DOWN", "EDIT", "FLAG",
        "FONT", "GAME", "HELP", "HIDE", "HOME", "INFO", "LEAF", "LINK",
        "MAIL", "MENU", "MUTE", "MORE", "MOVE", "PLAY", "SAVE", "SEND",
        "SYNC", "UNIT", "VIEW", "WIFI", "ZOOM", "ALBUM", "BRUSH", "BROOM",
        "CLOSE", "CLOUD", "EMBED", "GLOBE", "HEART", "LABEL", "MEDIA", "MOVIE",
        "MUSIC", "ROBOT", "PAUSE", "PASTE", "PHOTO", "PHONE", "PRINT", "SHARE",
        "TILES", "UNPIN", "VIDEO", "TRAIN", "ADD_TO", "ACCEPT", "CAMERA", "CANCEL",
        "DELETE", "FOLDER", "FILTER", "MARKET", "SCROLL", "LAYOUT", "GITHUB", "UPDATE",
        "REMOVE", "RETURN", "PEOPLE", "QRCODE", "RINGER", "ROTATE", "SEARCH", "VOLUME",
        "FRIGID", "SAVE_AS", "ZOOM_IN", "CONNECT", "HISTORY", "SETTING", "PALETTE", "MESSAGE",
        "FIT_PAGE", "ZOOM_OUT", "AIRPLANE", "ASTERISK", "CALORIES", "CALENDAR", "FEEDBACK", "LIBRARY",
        "MINIMIZE", "CHECKBOX", "DOCUMENT", "LANGUAGE", "DOWNLOAD", "QUESTION", "SPEAKERS", "DATE_TIME",
        "FONT_SIZE", "HOME_FILL", "PAGE_LEFT", "SAVE_COPY", "SEND_FILL", "SKIP_BACK", "SPEED_OFF", "ALIGNMENT",
        "BLUETOOTH", "COMPLETED", "CONSTRACT", "HEADPHONE", "MEGAPHONE", "PROJECTOR", "EDUCATION", "LEFT_ARROW",
        "ERASE_TOOL", "PAGE_RIGHT", "PLAY_SOLID", "BOOK_SHELF", "HIGHTLIGHT", "FOLDER_ADD", "PAUSE_BOLD", "PENCIL_INK",
        "PIE_SINGLE", "QUICK_NOTE", "SPEED_HIGH", "STOP_WATCH", "ZIP_FOLDER", "BASKETBALL", "BRIGHTNESS", "DICTIONARY",
        "MICROPHONE", "ARROW_DOWN", "FULL_SCREEN", "MIX_VOLUMES", "REMOVE_FROM", "RIGHT_ARROW", "QUIET_HOURS", "FINGERPRINT",
        "APPLICATION", "CERTIFICATE", "TRANSPARENT", "IMAGE_EXPORT", "SPEED_MEDIUM", "LIBRARY_FILL", "MUSIC_FOLDER", "POWER_BUTTON",
        "SKIP_FORWARD", "CARE_UP_SOLID", "ACCEPT_MEDIUM", "CANCEL_MEDIUM", "CHEVRON_RIGHT", "CLIPPING_TOOL", "SEARCH_MIRROR", "SHOPPING_CART",
        "FONT_INCREASE", "BACK_TO_WINDOW", "COMMAND_PROMPT", "CLOUD_DOWNLOAD", "DICTIONARY_ADD", "CARE_DOWN_SOLID", "CARE_LEFT_SOLID", "CLEAR_SELECTION",
        "DEVELOPER_TOOLS", "BACKGROUND_FILL", "CARE_RIGHT_SOLID", "CHEVRON_DOWN_MED", "CHEVRON_RIGHT_MED", "EMOJI_TAB_SYMBOLS", "EXPRESSIVE_INPUT_ENTRY", "SHIFTS",
    ];

    public static bool Contains(string name) => Array.IndexOf(Names, name) >= 0;

    /// <summary>这个图标在字体里的字符；没有这个名字时是“应用”。</summary>
    public static string Glyph(string name) => ((char)(0xE000 + (Array.IndexOf(Names, name) is >= 0 and var i ? i : Array.IndexOf(Names, Fallback)))).ToString();
}
