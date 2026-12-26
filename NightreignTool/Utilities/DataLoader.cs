using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using NightreignTool.Enums;
using NightreignTool.GameIds;
using NightreignTool.Models;
using NightreignTool.Properties;

namespace NightreignTool.Utilities
{
    public static class DataLoader
    {
        
        
        

        internal static string[] ParseCsvLine(string line)
        {
            var parts = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;

            foreach (char c in line)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }

            parts.Add(current.ToString());

            return parts.ToArray();
        }
        

        public static List<T> GetSimpleList<T>(string resourceName, Func<string, T> parser)
        {
            List<T> items = new List<T>();
            string csvData = Resources.ResourceManager.GetString(resourceName);

            if (string.IsNullOrWhiteSpace(csvData)) return items;

            using StringReader reader = new StringReader(csvData);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                items.Add(parser(line.Trim()));
            }

            return items;
        }
        

        public static List<Weather> GetWeatherTypes()
        {
            List<Weather> weathers = new List<Weather>();
            string csvData = Resources.WeatherTypes;
            if (string.IsNullOrWhiteSpace(csvData)) return weathers;

            using StringReader reader = new StringReader(csvData);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] parts = line.Split(',');
                sbyte weatherType = sbyte.Parse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture);
                string name = parts[1];
                weathers.Add(new Weather(weatherType, name));
            }

            return weathers;
        }
        

        public static Dictionary<int, GoalInfo> LoadGoalInfo()
        {
            Dictionary<int, GoalInfo> goalInfos = new Dictionary<int, GoalInfo>();
            string csvData = Resources.GoalInfo;

            using StringReader reader = new StringReader(csvData);

            reader.ReadLine();

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;

                string[] parts = line.Split(',');

                int goalId = int.Parse(parts[0], CultureInfo.InvariantCulture);
                string name = parts[1];

                List<GoalParamDef> goalParams = new List<GoalParamDef>();

                if (parts.Length > 2 && !string.IsNullOrEmpty(parts[2]))
                {
                    var paramParts = parts[2].Split(';');

                    foreach (var param in paramParts)
                    {
                        var segments = param.Split(':');
                        var paramDef = ParseParamDef(segments);
                        goalParams.Add(paramDef);
                    }
                }

                goalInfos[goalId] = new GoalInfo
                {
                    GoalName = name,
                    ParamNames = goalParams
                };
            }

            return goalInfos;
        }

        private static GoalParamDef ParseParamDef(string[] segments)
        {
            var name = segments[0];

            if (segments.Length == 1)
                return new GoalParamDef(name, ParamType.Float, null);

            var typeName = segments[1].ToLower();

            return typeName switch
            {
                "int" => new GoalParamDef(name, ParamType.Int, null),
                "uint" => new GoalParamDef(name, ParamType.UInt, null),
                "bool" => new GoalParamDef(name, ParamType.Bool, null),
                "float" => new GoalParamDef(name, ParamType.Float, null),
                _ => new GoalParamDef(name, ParamType.Enum, typeName)
            };
        }

        public static Dictionary<TKey, TValue> GetSimpleDict<TKey, TValue>(
            string resourceName,
            Func<string, TKey> keyParser,
            Func<string, TValue> valueParser,
            char delimiter = ',')
        {
            var dict = new Dictionary<TKey, TValue>();
            string csvData = Resources.ResourceManager.GetString(resourceName);

            if (string.IsNullOrWhiteSpace(csvData)) return dict;

            using StringReader reader = new StringReader(csvData);
            reader.ReadLine();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;

                string[] parts = line.Split(delimiter);
                dict[keyParser(parts[0])] = valueParser(parts[1]);
            }

            return dict;
        }
    }
}