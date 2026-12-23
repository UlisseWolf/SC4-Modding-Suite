using System;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Writes the SC4PLUGINDESC XML that describes an exemplar, as Ilive Reader's
/// <c>DlgXmlGen::OnGenerate</c> does. Numbers always have a decimal point, whatever the PC's
/// regional settings, and text is escaped so a name containing "&amp;" or a quote still gives
/// valid XML.
///
/// <para>
/// Confidence: <b>probable</b>. Follows the reference source above; the result is not compared with
/// Ilive Reader's own.
/// </para>
/// </summary>
public static class PluginDescriptionXml
{
    private const uint OccupantSizePropertyId = 0x27812810;
    private const uint ResourceKeyType1PropertyId = 0x27812821;

    /// <param name="modelFileName">The .SC4Model file to name; if blank, one is made from the model's TGI.</param>
    public static string Generate(DBPFEntryEXMP exemplar, string? modelFileName)
    {
        exemplar.Decode();

        var xml = new StringBuilder();
        xml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<SC4PLUGINDESC Version=\"0x00000030\">\r\n");

        if (Values(exemplar, OccupantSizePropertyId) is { Length: >= 3 } size)
        {
            xml.Append($"<DIMENSIONS Depth=\"{Decimal(size.GetValue(2))}\" Height=\"{Decimal(size.GetValue(1))}\" Width=\"{Decimal(size.GetValue(0))}\"/>\r\n");
        }

        if (Values(exemplar, ResourceKeyType1PropertyId) is { Length: >= 3 } key)
        {
            var type = Convert.ToUInt32(key.GetValue(0));
            var group = Convert.ToUInt32(key.GetValue(1));
            var instance = Convert.ToUInt32(key.GetValue(2));
            var fileName = string.IsNullOrWhiteSpace(modelFileName)
                ? $"model-0x{type:x8}_0x{group:x8}_0x{instance:x8}.SC4Model"
                : modelFileName;
            xml.Append($"<PLUGIN File=\"{SecurityElement.Escape(fileName)}\" ResKey=\"0x{type:x8}-0x{group:x8}-0x{instance:x8}\"/>\r\n");
        }

        foreach (var (id, property) in exemplar.ListOfProperties.OrderBy(p => p.Key))
        {
            xml.Append($"<PROPERTY ID=\"0x{id:x8}\" Value=\"{SecurityElement.Escape(FormatValue(property))}\"/>\r\n");
        }

        return xml.Append("</SC4PLUGINDESC>").ToString();
    }

    private static Array? Values(DBPFEntryEXMP exemplar, uint propertyId) =>
        exemplar.ListOfProperties.TryGetValue(propertyId, out var property) ? property.GetTypedData() : null;

    private static string Decimal(object? value) => Convert.ToSingle(value).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>Same value formatting as Ilive Reader's DlgXmlGen::OnGenerate switch, per csDBPF PropertyDataType.</summary>
    private static string FormatValue(DBPFProperty property)
    {
        var data = property.GetTypedData();
        return property.DataType switch
        {
            DBPFProperty.PropertyDataType.STRING => data is char[] chars ? new string(chars) : string.Join("", data.Cast<object>()),
            DBPFProperty.PropertyDataType.UINT32 => string.Join(" ", data.Cast<object>().Select(v => $"0x{Convert.ToUInt32(v):X8}")),
            DBPFProperty.PropertyDataType.UINT8 => string.Join(" ", data.Cast<object>().Select(v => $"0x{Convert.ToByte(v):X2}")),
            DBPFProperty.PropertyDataType.FLOAT32 => string.Join(" ", data.Cast<object>().Select(v => Decimal(v))),
            DBPFProperty.PropertyDataType.BOOL or DBPFProperty.PropertyDataType.SINT32 or DBPFProperty.PropertyDataType.SINT64 =>
                string.Join(" ", data.Cast<object>().Select(v => Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture))),
            _ => string.Join(" ", data.Cast<object>().Select(v => v?.ToString() ?? string.Empty)),
        };
    }
}
