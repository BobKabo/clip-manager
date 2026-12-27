using System.Text.Json.Nodes;
using ClippyRekorder.Native;

namespace ClippyRekorder;

/// <summary>
/// Beschreibt Einstellseiten von OBS als JSON (Regler, Listen, Haken mit Grenzen und deutschen Namen). Clippy baut daraus seine Karten.
/// So lässt sich jeder Encoder, Filter und jede Quelle genau so einstellen wie in OBS, ohne dass Clippy sie einzeln kennen muss.
/// </summary>
internal static class Describe
{
    private const uint HasVideo = 1 << 0, HasAudio = 1 << 1, Deprecated = 1 << 8, Disabled = 1 << 10;

    /// <summary>Tonquellen, die im Mixer Sinn ergeben. Andere (Mediendatei, Browser …) brauchen eine Szene.</summary>
    private static readonly string[] Inputs =
        ["wasapi_input_capture", "wasapi_output_capture", "wasapi_process_output_capture", "pulse_input_capture", "pulse_output_capture"];

    /// <summary>Alles, was es zum Aussuchen gibt.</summary>
    public static JsonObject Catalog()
    {
        var filters = new JsonArray();
        foreach (var id in Obs.FilterTypes().Append("vst_filter").Distinct())
        {
            var flags = Obs.obs_get_source_output_flags(id);
            if (id == "vst_filter")
            {
                // Das Modul dafür wird erst geladen, wenn es jemand benutzt
                filters.Add(new JsonObject { ["id"] = id, ["name"] = "VST-2-Plugin" });
            }
            else if ((flags & HasAudio) != 0 && (flags & (HasVideo | Deprecated | Disabled)) == 0)
            {
                filters.Add(new JsonObject { ["id"] = id, ["name"] = Obs.SourceName(id) });
            }
        }

        var encoders = new JsonArray();
        foreach (var id in Obs.EncoderTypes().Where(id => !EncoderChoice.IsHidden(id)))
        {
            encoders.Add(new JsonObject
            {
                ["id"] = id, ["name"] = Obs.EncoderName(id), ["codec"] = Obs.EncoderCodec(id), ["video"] = EncoderChoice.IsVideo(id),
            });
        }

        var there = Obs.InputTypes().ToHashSet();
        return new JsonObject
        {
            ["obs"] = Obs.Version,
            ["filters"] = filters,
            ["encoders"] = encoders,
            ["inputs"] = new JsonArray([.. Inputs.Where(there.Contains)
                .Select(id => new JsonObject { ["id"] = id, ["name"] = Obs.SourceName(id) })]),
        };
    }

    /// <summary>
    /// Einstellseite zu einer Art (<paramref name="kind"/>: input, filter oder encoder) mit diesen Werten. Was von einem anderen Wert abhängt
    /// (z. B. „Bitrate“ nur bei CBR), ist passend ein- oder ausgeblendet.
    /// </summary>
    public static JsonObject? Page(string kind, string id, JsonObject settings)
    {
        nint properties, source = 0, values;
        if (kind == "encoder")
        {
            if (!Obs.EncoderTypes().Contains(id))
            {
                return null;
            }

            properties = Obs.obs_get_encoder_properties(id);
            values = Obs.obs_encoder_defaults(id);
            Apply(values, settings);
        }
        else if (kind == "filter")
        {
            // Manche Filter (z. B. der Expander) verraten ihre Seite nur, wenn es sie wirklich gibt
            var data = ObsCore.Data(settings);
            source = ObsCore.CanUse(id, settings) ? Obs.obs_source_create_private(id, "Vorschau", data) : 0;
            Obs.obs_data_release(data);
            if (source == 0)
            {
                return null;
            }

            properties = Obs.obs_source_properties(source);
            values = Obs.obs_source_get_settings(source);
        }
        else
        {
            if (!Obs.InputTypes().Contains(id))
            {
                return null;
            }

            properties = Obs.obs_get_source_properties(id);
            values = Obs.obs_get_source_defaults(id);
            Apply(values, settings);
        }

        try
        {
            if (properties == 0)
            {
                return new JsonObject { ["properties"] = new JsonArray(), ["values"] = new JsonObject() };
            }

            Refresh(properties, values);
            return new JsonObject
            {
                ["properties"] = List(properties),
                ["values"] = Values(values),
            };
        }
        finally
        {
            if (properties != 0)
            {
                Obs.obs_properties_destroy(properties);
            }

            Obs.obs_data_release(values);
            if (source != 0)
            {
                Obs.obs_source_release(source);
            }
        }
    }

    private static JsonNode? Values(nint values)
    {
        if (OperatingSystem.IsWindows())
        {
            return JsonNode.Parse(Obs.Text(Obs.obs_data_get_json_with_defaults(values)));
        }

        // Zum Testen unter Linux: Das OBS dort ist älter und kann das nicht in einem Rutsch
        var all = Obs.obs_data_get_defaults(values);
        Obs.obs_data_apply(all, values);
        var json = JsonNode.Parse(Obs.Text(Obs.obs_data_get_json(all)));
        Obs.obs_data_release(all);
        return json;
    }

    private static void Apply(nint values, JsonObject settings)
    {
        var data = ObsCore.Data(settings);
        Obs.obs_data_apply(values, data);
        Obs.obs_data_release(data);
    }

    /// <summary>Wie beim Öffnen der Seite in OBS: Jede Einstellung meldet sich einmal als „geändert“ und blendet dabei andere ein oder aus.</summary>
    private static void Refresh(nint properties, nint values)
    {
        for (var p = Obs.obs_properties_first(properties); p != 0;)
        {
            Obs.obs_property_modified(p, values);
            if (Obs.obs_property_get_type(p) == 12 && Obs.obs_property_group_content(p) is var group && group != 0)
            {
                Refresh(group, values);
            }

            if (!Obs.obs_property_next(ref p))
            {
                break;
            }
        }
    }

    private static JsonArray List(nint properties)
    {
        var list = new JsonArray();
        for (var p = Obs.obs_properties_first(properties); p != 0;)
        {
            if (Obs.obs_property_visible(p) && One(p) is { } item)
            {
                item["name"] = Obs.Text(Obs.obs_property_name(p));
                item["label"] = Obs.Text(Obs.obs_property_description(p));
                item["enabled"] = Obs.obs_property_enabled(p);
                if (Obs.Text(Obs.obs_property_long_description(p)) is { Length: > 0 } help)
                {
                    item["help"] = help;
                }

                list.Add(item);
            }

            if (!Obs.obs_property_next(ref p))
            {
                break;
            }
        }

        return list;
    }

    /// <summary>null = kann Clippy nicht zeigen (Knöpfe, Schriftart, Farbe).</summary>
    private static JsonObject? One(nint p) => Obs.obs_property_get_type(p) switch
    {
        1 => new JsonObject { ["type"] = "bool" },
        2 => new JsonObject
        {
            ["type"] = "int", ["min"] = Obs.obs_property_int_min(p), ["max"] = Obs.obs_property_int_max(p), ["step"] = Obs.obs_property_int_step(p),
            ["slider"] = Obs.obs_property_int_type(p) == 1, ["suffix"] = Obs.Text(Obs.obs_property_int_suffix(p)),
        },
        3 => new JsonObject
        {
            ["type"] = "float", ["min"] = Obs.obs_property_float_min(p), ["max"] = Obs.obs_property_float_max(p), ["step"] = Obs.obs_property_float_step(p),
            ["slider"] = Obs.obs_property_float_type(p) == 1, ["suffix"] = Obs.Text(Obs.obs_property_float_suffix(p)),
        },
        4 => Obs.obs_property_text_type(p) switch
        {
            3 => new JsonObject { ["type"] = "info" },
            1 => null, // Passwort, kommt beim Aufnehmen nicht vor
            var kind => new JsonObject { ["type"] = "text", ["lines"] = kind == 2 },
        },
        5 => new JsonObject { ["type"] = "path", ["folder"] = Obs.obs_property_path_type(p) == 2, ["filter"] = Obs.Text(Obs.obs_property_path_filter(p)) },
        6 => Choice(p),
        12 => new JsonObject
        {
            ["type"] = "group", ["checkable"] = Obs.obs_property_group_type(p) == 2, ["items"] = List(Obs.obs_property_group_content(p)),
        },
        _ => null,
    };

    private static JsonObject Choice(nint p)
    {
        var format = Obs.obs_property_list_format(p);
        var items = new JsonArray();
        for (nuint i = 0; i < Obs.obs_property_list_item_count(p); i++)
        {
            items.Add(new JsonObject
            {
                ["label"] = Obs.Text(Obs.obs_property_list_item_name(p, i)),
                ["value"] = format switch
                {
                    1 => Obs.obs_property_list_item_int(p, i),
                    2 => Obs.obs_property_list_item_float(p, i),
                    4 => Obs.obs_property_list_item_bool(p, i),
                    _ => Obs.Text(Obs.obs_property_list_item_string(p, i)),
                },
                ["disabled"] = Obs.obs_property_list_item_disabled(p, i),
            });
        }

        return new JsonObject { ["type"] = "list", ["editable"] = Obs.obs_property_list_type(p) == 1, ["items"] = items };
    }
}
