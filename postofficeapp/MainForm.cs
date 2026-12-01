using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace postofficeapp;

public sealed class MainForm : Form
{
    private const string ApiEndpoint = "https://localhost:44390/api/getcheckinfo";
    private const string UpdateApiEndpoint = "https://localhost:44390/api/updatecheckstatus";

    private readonly HttpClient _httpClient = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private readonly TextBox _bpNumberTextBox;
    private readonly TextBox _checkNumberTextBox;
    private readonly TextBox _nisNumberTextBox;
    private readonly DataGridView _resultsGrid;
    private readonly RichTextBox _activityLog;
    private readonly Button _searchButton;
    private readonly Button _cashButton;
    private readonly List<CheckInfo> _checkResults = [];

    public MainForm()
    {
        Text = "Post Office Check Cashing";
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font(FontFamily.GenericSansSerif, 9F);

        var bpLabel = new Label
        {
            Text = "BP Number:",
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0)
        };
        _bpNumberTextBox = new TextBox { Dock = DockStyle.Fill, MaxLength = 8 };
        _bpNumberTextBox.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
            {
                e.Handled = true;
            }
        };
        _bpNumberTextBox.TextChanged += (_, _) =>
        {
            var digits = new string(_bpNumberTextBox.Text.Where(char.IsDigit).Take(8).ToArray());
            if (_bpNumberTextBox.Text != digits)
            {
                _bpNumberTextBox.Text = digits;
                _bpNumberTextBox.SelectionStart = digits.Length;
            }
        };

        var checkLabel = new Label
        {
            Text = "Check Number:",
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0)
        };
        _checkNumberTextBox = new TextBox { Dock = DockStyle.Fill };

        _searchButton = new Button { Text = "Search", Dock = DockStyle.Fill, Margin = new Padding(8, 0, 0, 0) };
        _searchButton.Click += async (_, _) => await SearchAsync();

        var searchLayout = new TableLayoutPanel
        {
            Location = new Point(20, 18),
            Size = new Size(840, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ColumnCount = 5,
            RowCount = 1
        };
        searchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        searchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        searchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
        searchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        searchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        searchLayout.Controls.Add(bpLabel, 0, 0);
        searchLayout.Controls.Add(_bpNumberTextBox, 1, 0);
        searchLayout.Controls.Add(checkLabel, 2, 0);
        searchLayout.Controls.Add(_checkNumberTextBox, 3, 0);
        searchLayout.Controls.Add(_searchButton, 4, 0);

        _resultsGrid = new DataGridView
        {
            Location = new Point(20, 60),
            Size = new Size(840, 300),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        _resultsGrid.Columns.Add(CreateColumn("BusPartner", "Bus Partner"));
        _resultsGrid.Columns.Add(CreateColumn("Name", "Name"));
        _resultsGrid.Columns.Add(CreateColumn("NationalId", "National ID"));
        _resultsGrid.Columns.Add(CreateColumn("ChequeNumber", "Cheque Number"));
        _resultsGrid.Columns.Add(CreateColumn("Status", "Status"));
        _resultsGrid.Columns.Add(CreateColumn("AmountPaid", "Amount Paid"));
        _resultsGrid.SelectionChanged += (_, _) => UpdateCashControls();

        var nisLabel = new Label { Text = "NIS Number:", AutoSize = true, Location = new Point(20, 378) };
        _nisNumberTextBox = new TextBox { Location = new Point(105, 374), Width = 220 };

        _cashButton = new Button
        {
            Text = "Cash Selected Cheque",
            Location = new Point(345, 372),
            Size = new Size(155, 27),
            Enabled = false
        };
        _cashButton.Click += async (_, _) => await CashSelectedChequeAsync();

        _activityLog = new RichTextBox
        {
            Location = new Point(20, 410),
            Size = new Size(840, 150),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            ReadOnly = true,
            BackColor = SystemColors.Window
        };

        Controls.AddRange([
            searchLayout,
            _resultsGrid, nisLabel, _nisNumberTextBox, _cashButton, _activityLog
        ]);

        AcceptButton = _searchButton;
        FormClosing += (_, _) => _httpClient.Dispose();
    }

    private static DataGridViewTextBoxColumn CreateColumn(string propertyName, string headerText)
    {
        return new DataGridViewTextBoxColumn
        {
            DataPropertyName = propertyName,
            HeaderText = headerText
        };
    }

    private async Task SearchAsync()
    {
        var bpNumber = _bpNumberTextBox.Text.Trim();
        var checkNumber = _checkNumberTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(bpNumber) || string.IsNullOrWhiteSpace(checkNumber))
        {
            MessageBox.Show(this, "Enter both a BP number and check number.", "Required information", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!bpNumber.All(char.IsDigit) || bpNumber.Length > 8)
        {
            MessageBox.Show(this, "BP number must contain at most 8 digits.", "Invalid BP number", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _bpNumberTextBox.Focus();
            _bpNumberTextBox.SelectAll();
            return;
        }

        SetBusy(true);
        _checkResults.Clear();
        _resultsGrid.DataSource = null;
        _nisNumberTextBox.Clear();

        var lookupRequest = new { bp = bpNumber, check = checkNumber };
        AppendLog($"POST {ApiEndpoint}");
        AppendLog(JsonSerializer.Serialize(lookupRequest, _jsonOptions));

        try
        {
            using var response = await _httpClient.PostAsJsonAsync(ApiEndpoint, lookupRequest, _jsonOptions);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                AppendLog($"API request failed ({(int)response.StatusCode} {response.ReasonPhrase}): {errorBody}");
                return;
            }

            await using var responseStream = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(responseStream);
            if (!document.RootElement.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Array)
            {
                AppendLog("The API response did not contain a valid payload array.");
                return;
            }

            if (payload.GetArrayLength() == 0)
            {
                AppendLog("No check information found.");
                return;
            }

            foreach (var item in payload.EnumerateArray())
            {
                _checkResults.Add(new CheckInfo
                {
                    BusPartner = GetValue(item, "BusPartner"),
                    Name = GetValue(item, "Name"),
                    NationalId = GetValue(item, "National ID"),
                    ChequeNumber = GetValue(item, "Cheque Number"),
                    Status = GetValue(item, "Status"),
                    AmountPaid = GetValue(item, "Amount Paid")
                });
            }

            _resultsGrid.DataSource = _checkResults;
            AppendLog($"Found {_checkResults.Count} check record(s).");
        }
        catch (HttpRequestException exception)
        {
            AppendLog($"Could not contact the API: {exception.Message}");
        }
        catch (JsonException exception)
        {
            AppendLog($"Could not parse the API response: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task CashSelectedChequeAsync()
    {
        if (_resultsGrid.CurrentRow?.DataBoundItem is not CheckInfo selected)
        {
            return;
        }

        var nisNumber = _nisNumberTextBox.Text;
        if (string.IsNullOrWhiteSpace(nisNumber))
        {
            MessageBox.Show(this, "Enter an NIS number before cashing the cheque.", "NIS number required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _nisNumberTextBox.Focus();
            return;
        }

        if (!TryParseAmount(selected.AmountPaid, out var chequeAmount))
        {
            AppendLog("Cannot generate the JSON: Amount Paid is missing or invalid.");
            return;
        }

        var cashRequest = new
        {
            chequeNumber = selected.ChequeNumber,
            postOfficeCode = GeneratePostOfficeCode(),
            nationalRegistrationNumber = selected.NationalId,
            chequeAmount,
            NISNumber = nisNumber,
            cashedDate = DateOnly.FromDateTime(DateTime.Today)
        };

        SetBusy(true);
        AppendLog($"POST {UpdateApiEndpoint}");
        AppendLog("Cash request JSON:");
        AppendLog(JsonSerializer.Serialize(cashRequest, _jsonOptions));

        try
        {
            using var updateResponse = await _httpClient.PostAsJsonAsync(UpdateApiEndpoint, cashRequest, _jsonOptions);
            var updateResponseBody = await updateResponse.Content.ReadAsStringAsync();
            var responseLabel = updateResponse.IsSuccessStatusCode ? "Update API response" : "Update API request failed";
            AppendLog($"{responseLabel} ({(int)updateResponse.StatusCode} {updateResponse.ReasonPhrase}):");
            AppendLog(string.IsNullOrWhiteSpace(updateResponseBody) ? "(empty response)" : updateResponseBody);
        }
        catch (HttpRequestException exception)
        {
            AppendLog($"Could not contact the API: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateCashControls()
    {
        var openSelected = _resultsGrid.CurrentRow?.DataBoundItem is CheckInfo selected
            && string.Equals(selected.Status, "Open", StringComparison.OrdinalIgnoreCase);
        _cashButton.Enabled = openSelected;
    }

    private void SetBusy(bool busy)
    {
        _searchButton.Enabled = !busy;
        _cashButton.Enabled = !busy && _resultsGrid.CurrentRow?.DataBoundItem is CheckInfo selected
            && string.Equals(selected.Status, "Open", StringComparison.OrdinalIgnoreCase);
        UseWaitCursor = busy;
    }

    private void AppendLog(string text)
    {
        if (_activityLog.TextLength > 0)
        {
            _activityLog.AppendText(Environment.NewLine);
        }

        _activityLog.AppendText(text);
        _activityLog.SelectionStart = _activityLog.TextLength;
        _activityLog.ScrollToCaret();
    }

    private static string GetValue(JsonElement item, string propertyName)
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty(propertyName, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return string.Empty;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : value.ToString();
    }

    private static bool TryParseAmount(string text, out decimal result)
    {
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }

    private static string GeneratePostOfficeCode()
    {
        var digits = string.Concat(Enumerable.Range(0, 9).Select(_ => RandomNumberGenerator.GetInt32(10)));
        var suffix = (char)('A' + RandomNumberGenerator.GetInt32(26));
        return $"GPS{digits}{suffix}";
    }

    private sealed class CheckInfo
    {
        public string BusPartner { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string NationalId { get; init; } = string.Empty;
        public string ChequeNumber { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string AmountPaid { get; init; } = string.Empty;
    }
}
