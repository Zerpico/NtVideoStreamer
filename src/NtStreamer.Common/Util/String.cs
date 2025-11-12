using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NtStreamer.Common.Util;

internal static class StringExtension
{
    public static string FindSubStr(this string buf, string start, string end, int bufSize = 0)
    {
        if (bufSize <= 0 || bufSize > buf.Length)
        {
            bufSize = buf.Length;
        }

        int msgStart = 0;
        int msgEnd = bufSize;
        int len = 0;

        if (!string.IsNullOrEmpty(start))
        {
            len = start.Length;
            msgStart = buf.IndexOf(start);
        }

        if (msgStart == -1)
        {
            return "";
        }

        string bufStart = buf.Substring(msgStart + len);

        if (!string.IsNullOrEmpty(end))
        {
            msgEnd = bufStart.IndexOf(end);
            if (msgEnd == -1)
            {
                msgEnd = bufSize;
            }
        }

        return bufStart.Substring(0, Math.Min(bufStart.Length, msgEnd));
    }

    public static Dictionary<string, string> SplitToDictionary(this string str, string vecDelim, string mapDelim,
        string trimStr = " ", bool toLower = false)
    {
        Dictionary<string, string> ret = new();
        var arg_vec = str.Split(vecDelim);

        foreach (var key_val in arg_vec)
        {
            if (string.IsNullOrEmpty(key_val))
            {
                continue;
            }
            var pos = key_val.IndexOf(mapDelim);
            if (pos != -1)
            {
                var key = key_val.Substring(0, pos);
                key = trimWithChar(key, trimStr);

                if (toLower)
                {
                    key = key.ToLower();
                }
                var val = key_val.Substring(pos + mapDelim.Length);
                val = trimWithChar(val, trimStr);
                ret[key] = val;
            }
        }
        return ret;
    }

    private static string trimWithChar(string str, string chars)
    {
        Regex pattern = new("^[" + chars + "]");
        str = pattern.Replace(str, "");

        Regex patternback = new("[" + chars + "]$");
        return patternback.Replace(str, "");
    }
}