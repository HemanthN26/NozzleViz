using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

public static class CSVLoader
{
    public static FlowDataset Load(TextAsset csvFile)
    {
        if (csvFile == null)
        {
            Debug.LogError("CSVLoader: Missing CSV TextAsset.");
            return new FlowDataset();
        }

        return Parse(csvFile.text);
    }

    private static FlowDataset Parse(string csvText)
    {
        FlowDataset dataset = new FlowDataset();

        string[] lines = csvText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
        {
            Debug.LogWarning("CSVLoader: CSV has headers but no data rows.");
            return dataset;
        }

        string[] headers = SplitLine(lines[0]);
        Dictionary<string, int> columns = BuildColumnLookup(headers);

        for (int i = 1; i < lines.Length; i++)
        {
            string[] cells = SplitLine(lines[i]);

            FlowSample sample = new FlowSample
            {
                position = ReadFloat(cells, columns, "Position", i - 1),
                mach = ReadFloat(cells, columns, "Mach", 0f),
                pressure = ReadFloat(cells, columns, "Pressure", 0f),
                temperature = ReadFloat(cells, columns, "Temperature", 0f),
                velocity = ReadFloat(cells, columns, "Velocity", 0f),
                density = ReadFloat(cells, columns, "Density", 0f)
            };

            dataset.Samples.Add(sample);
        }

        Debug.Log($"CSVLoader: Loaded {dataset.Count} rows.");
        return dataset;
    }

    private static Dictionary<string, int> BuildColumnLookup(string[] headers)
    {
        Dictionary<string, int> columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < headers.Length; i++)
        {
            string header = headers[i].Trim();
            if (!columns.ContainsKey(header))
            {
                columns.Add(header, i);
            }
        }

        return columns;
    }

    private static string[] SplitLine(string line)
    {
        return line.Split(',');
    }

    private static float ReadFloat(string[] cells, Dictionary<string, int> columns, string columnName, float fallback)
    {
        if (!columns.TryGetValue(columnName, out int columnIndex) || columnIndex >= cells.Length)
        {
            return fallback;
        }

        string raw = cells[columnIndex].Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return fallback;
        }

        if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
        {
            return value;
        }

        Debug.LogWarning($"CSVLoader: Could not parse '{raw}' in column '{columnName}'.");
        return fallback;
    }
}
