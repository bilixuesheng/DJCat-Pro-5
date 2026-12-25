namespace DJCat.Core.Home;

/// <summary>
/// 图标库：Windows 自带的图标字体（Win11 是 Segoe Fluent Icons，Win10 是 Segoe MDL2 Assets）里的字形。
/// 名字沿用 Pro 5 的，主页卡片存的就是它；Pro 5 有而系统没有的，用意思最近的。
/// </summary>
public static class IconLibrary
{
    public const string Fallback = "APPLICATION";

    /// <summary>只有它不在系统字体里，界面另外带了一款字体。</summary>
    public const string GitHub = "GITHUB";

    private static readonly Dictionary<string, char> Glyphs = new()
    {
        ["UP"] = '\uE74A', ["ADD"] = '\uE710', ["BUS"] = '\uE806', ["CAR"] = '\uE804',
        ["CUT"] = '\uE8C6', ["IOT"] = '\uF22C', ["PIN"] = '\uE718', ["TAG"] = '\uE8EC',
        ["VPN"] = '\uE705', ["CAFE"] = '\uEC32', ["CHAT"] = '\uE8F2', ["COPY"] = '\uE8C8',
        ["CODE"] = '\uE943', ["DOWN"] = '\uE74B', ["EDIT"] = '\uE70F', ["FLAG"] = '\uE7C1',
        ["FONT"] = '\uE8D2', ["GAME"] = '\uE7FC', ["HELP"] = '\uE9CE', ["HIDE"] = '\uE9A9',
        ["HOME"] = '\uE80F', ["INFO"] = '\uE946', ["LEAF"] = '\uE8BE', ["LINK"] = '\uE8A7',
        ["MAIL"] = '\uE715', ["MENU"] = '\uE700', ["MUTE"] = '\uE74F', ["MORE"] = '\uE712',
        ["MOVE"] = '\uE759', ["PLAY"] = '\uE768', ["SAVE"] = '\uE74E', ["SEND"] = '\uE724',
        ["SYNC"] = '\uE895', ["UNIT"] = '\uECC6', ["VIEW"] = '\uE890', ["WIFI"] = '\uE701',
        ["ZOOM"] = '\uE71E', ["ALBUM"] = '\uE93C', ["BRUSH"] = '\uE771', ["BROOM"] = '\uEA99',
        ["CLOSE"] = '\uE711', ["CLOUD"] = '\uE753', ["EMBED"] = '\uE943', ["GLOBE"] = '\uE774',
        ["HEART"] = '\uEB51', ["LABEL"] = '\uE932', ["MEDIA"] = '\uEA69', ["MOVIE"] = '\uE714',
        ["MUSIC"] = '\uE8D6', ["ROBOT"] = '\uE99A', ["PAUSE"] = '\uE769', ["PASTE"] = '\uE77F',
        ["PHOTO"] = '\uE91B', ["PHONE"] = '\uE717', ["PRINT"] = '\uE749', ["SHARE"] = '\uE72D',
        ["TILES"] = '\uECA5', ["UNPIN"] = '\uE77A', ["VIDEO"] = '\uE8B2', ["TRAIN"] = '\uE7C0',
        ["ADD_TO"] = '\uECC8', ["ACCEPT"] = '\uE8FB', ["CAMERA"] = '\uE722', ["CANCEL"] = '\uE7A7',
        ["DELETE"] = '\uE74D', ["FOLDER"] = '\uE8B7', ["FILTER"] = '\uE71C', ["MARKET"] = '\uEAFC',
        ["SCROLL"] = '\uE8CB', ["LAYOUT"] = '\uF246', [GitHub] = '\uE000', ["UPDATE"] = '\uE777',
        ["REMOVE"] = '\uE738', ["RETURN"] = '\uE72B', ["PEOPLE"] = '\uE716', ["QRCODE"] = '\uED14',
        ["RINGER"] = '\uEA8F', ["ROTATE"] = '\uE7AD', ["SEARCH"] = '\uE721', ["VOLUME"] = '\uE767',
        ["FRIGID"] = '\uE9CA', ["SAVE_AS"] = '\uE792', ["ZOOM_IN"] = '\uE8A3', ["CONNECT"] = '\uE703',
        ["HISTORY"] = '\uE81C', ["SETTING"] = '\uE713', ["PALETTE"] = '\uE790', ["MESSAGE"] = '\uE8BD',
        ["FIT_PAGE"] = '\uE9A6', ["ZOOM_OUT"] = '\uE71F', ["AIRPLANE"] = '\uE709', ["ASTERISK"] = '\uEA38',
        ["CALORIES"] = '\uECAD', ["CALENDAR"] = '\uE787', ["FEEDBACK"] = '\uED15', ["LIBRARY"] = '\uE8F1',
        ["MINIMIZE"] = '\uE73F', ["CHECKBOX"] = '\uE73A', ["DOCUMENT"] = '\uE8A5', ["LANGUAGE"] = '\uF2B7',
        ["DOWNLOAD"] = '\uE896', ["QUESTION"] = '\uE897', ["SPEAKERS"] = '\uE7F5', ["DATE_TIME"] = '\uEC92',
        ["FONT_SIZE"] = '\uE8E9', ["HOME_FILL"] = '\uEA8A', ["PAGE_LEFT"] = '\uE760', ["SAVE_COPY"] = '\uEA35',
        ["SEND_FILL"] = '\uE725', ["SKIP_BACK"] = '\uED3C', ["SPEED_OFF"] = '\uEC48', ["ALIGNMENT"] = '\uE8E4',
        ["BLUETOOTH"] = '\uE702', ["COMPLETED"] = '\uE930', ["CONSTRACT"] = '\uE793', ["HEADPHONE"] = '\uE7F6',
        ["MEGAPHONE"] = '\uE789', ["PROJECTOR"] = '\uE95D', ["EDUCATION"] = '\uE7BE', ["LEFT_ARROW"] = '\uE72B',
        ["ERASE_TOOL"] = '\uE75C', ["PAGE_RIGHT"] = '\uE761', ["PLAY_SOLID"] = '\uF5B0', ["BOOK_SHELF"] = '\uE8F1',
        ["HIGHTLIGHT"] = '\uE7E6', ["FOLDER_ADD"] = '\uE8F4', ["PAUSE_BOLD"] = '\uF8AE', ["PENCIL_INK"] = '\uEE56',
        ["PIE_SINGLE"] = '\uEB05', ["QUICK_NOTE"] = '\uE70B', ["SPEED_HIGH"] = '\uEC4A', ["STOP_WATCH"] = '\uE916',
        ["ZIP_FOLDER"] = '\uE7B8', ["BASKETBALL"] = '\uE805', ["BRIGHTNESS"] = '\uE706', ["DICTIONARY"] = '\uE82D',
        ["MICROPHONE"] = '\uE720', ["ARROW_DOWN"] = '\uE70D', ["FULL_SCREEN"] = '\uE740', ["MIX_VOLUMES"] = '\uF4C3',
        ["REMOVE_FROM"] = '\uECC9', ["RIGHT_ARROW"] = '\uE72A', ["QUIET_HOURS"] = '\uE708', ["FINGERPRINT"] = '\uE928',
        ["APPLICATION"] = '\uE74C', ["CERTIFICATE"] = '\uEB95', ["TRANSPARENT"] = '\uE81E', ["IMAGE_EXPORT"] = '\uEE71',
        ["SPEED_MEDIUM"] = '\uEC49', ["LIBRARY_FILL"] = '\uE8F1', ["MUSIC_FOLDER"] = '\uE8D6', ["POWER_BUTTON"] = '\uE7E8',
        ["SKIP_FORWARD"] = '\uED3D', ["CARE_UP_SOLID"] = '\uEDDB', ["ACCEPT_MEDIUM"] = '\uF78C', ["CANCEL_MEDIUM"] = '\uF78A',
        ["CHEVRON_RIGHT"] = '\uE76C', ["CLIPPING_TOOL"] = '\uF406', ["SEARCH_MIRROR"] = '\uE721', ["SHOPPING_CART"] = '\uE7BF',
        ["FONT_INCREASE"] = '\uE8E8', ["BACK_TO_WINDOW"] = '\uE73F', ["COMMAND_PROMPT"] = '\uE756', ["CLOUD_DOWNLOAD"] = '\uE896',
        ["DICTIONARY_ADD"] = '\uE82E', ["CARE_DOWN_SOLID"] = '\uEDDC', ["CARE_LEFT_SOLID"] = '\uEDD9', ["CLEAR_SELECTION"] = '\uE8E6',
        ["DEVELOPER_TOOLS"] = '\uEC7A', ["BACKGROUND_FILL"] = '\uEF1F', ["CARE_RIGHT_SOLID"] = '\uEDDA', ["CHEVRON_DOWN_MED"] = '\uE972',
        ["CHEVRON_RIGHT_MED"] = '\uE974', ["EMOJI_TAB_SYMBOLS"] = '\uED58', ["EXPRESSIVE_INPUT_ENTRY"] = '\uF6B8', ["SHIFTS"] = '\uE823',
    };

    /// <summary>选图标时列出来的；几个名字是同一个字形时只列第一个。</summary>
    public static IEnumerable<string> Names => Glyphs.DistinctBy(g => g.Value).Select(g => g.Key);

    public static bool Contains(string name) => Glyphs.ContainsKey(name);

    /// <summary>这个图标的字符；没有这个名字时是“应用”。</summary>
    public static string Glyph(string name) => (Glyphs.TryGetValue(name, out var glyph) ? glyph : Glyphs[Fallback]).ToString();
}
