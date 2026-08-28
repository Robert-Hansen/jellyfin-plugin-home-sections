using Jellyfin.Plugin.HomeScreenSections.Configuration;
using Jellyfin.Plugin.HomeScreenSections.Helpers;

namespace Jellyfin.Plugin.HomeScreenSections.Tests.Helpers;

public class PluginConfigurationHelperTests
{
    [Fact]
    public void CreateCheckbox_populates_all_fields()
    {
        PluginConfigurationOption option = PluginConfigurationHelper.CreateCheckbox(
            "groupEpisodes",
            "Group Episodes",
            "Groups episodes into seasons",
            "AdminGroupEpisodes",
            defaultValue: true,
            required: true
        );

        CheckboxConfigurationOption checkbox = Assert.IsType<CheckboxConfigurationOption>(option);
        Assert.Equal(PluginConfigurationType.Checkbox, checkbox.Type);
        Assert.Equal("groupEpisodes", checkbox.Key);
        Assert.Equal("Group Episodes", checkbox.Name);
        Assert.Equal("Groups episodes into seasons", checkbox.Description);
        Assert.Equal(true, checkbox.DefaultValue);
        Assert.True(checkbox.Required);
        Assert.Equal("AdminGroupEpisodes", checkbox.TranslationKey);
    }

    [Fact]
    public void CreateCheckbox_defaults_to_false_and_not_required()
    {
        PluginConfigurationOption option = PluginConfigurationHelper.CreateCheckbox(
            "key",
            "name",
            "description",
            "translation"
        );

        Assert.Equal(false, option.DefaultValue);
        Assert.False(option.Required);
    }

    [Fact]
    public void CreateDropdown_uses_explicit_default_value()
    {
        IReadOnlyDictionary<string, string> options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["first"] = "First",
            ["second"] = "Second",
        };

        DropdownConfigurationOption dropdown = Assert.IsType<DropdownConfigurationOption>(
            PluginConfigurationHelper.CreateDropdown(
                "view",
                "View",
                "Pick a view",
                options,
                "AdminView",
                defaultValue: "second",
                required: true
            )
        );

        Assert.Equal(PluginConfigurationType.Dropdown, dropdown.Type);
        Assert.Equal("second", (string)dropdown.DefaultValue!);
        Assert.Same(options, dropdown.DropdownOptions);
        Assert.True(dropdown.Required);
        Assert.Equal("AdminView", dropdown.TranslationKey);
    }

    [Fact]
    public void CreateDropdown_falls_back_to_first_option_key_when_default_missing()
    {
        IReadOnlyDictionary<string, string> options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["only"] = "Only Option",
        };

        DropdownConfigurationOption dropdown = Assert.IsType<DropdownConfigurationOption>(
            PluginConfigurationHelper.CreateDropdown("view", "View", "Pick a view", options, "AdminView")
        );

        Assert.Equal("only", (string)dropdown.DefaultValue!);
        Assert.False(dropdown.Required);
    }

    [Fact]
    public void CreateTextBox_populates_validation_fields()
    {
        TextBoxConfigurationOption textBox = Assert.IsType<TextBoxConfigurationOption>(
            PluginConfigurationHelper.CreateTextBox(
                "url",
                "Url",
                "Service url",
                "AdminUrl",
                defaultValue: "https://localhost",
                required: true,
                placeholder: "https://...",
                minLength: 1,
                maxLength: 256,
                pattern: "^https://.*",
                validationMessage: "Must be https"
            )
        );

        Assert.Equal(PluginConfigurationType.TextBox, textBox.Type);
        Assert.Equal("url", textBox.Key);
        Assert.Equal("https://localhost", (string)textBox.DefaultValue!);
        Assert.True(textBox.Required);
        Assert.Equal("https://...", textBox.Placeholder);
        Assert.Equal(1, textBox.MinLength);
        Assert.Equal(256, textBox.MaxLength);
        Assert.Equal("^https://.*", textBox.Pattern);
        Assert.Equal("Must be https", textBox.ValidationMessage);
        Assert.Equal("AdminUrl", textBox.TranslationKey);
    }

    [Fact]
    public void CreateTextBox_defaults_to_empty_value_and_no_validation()
    {
        TextBoxConfigurationOption textBox = Assert.IsType<TextBoxConfigurationOption>(
            PluginConfigurationHelper.CreateTextBox("key", "name", "description", "translation")
        );

        Assert.Equal(string.Empty, textBox.DefaultValue);
        Assert.False(textBox.Required);
        Assert.Null(textBox.Placeholder);
        Assert.Null(textBox.MinLength);
        Assert.Null(textBox.MaxLength);
        Assert.Null(textBox.Pattern);
        Assert.Null(textBox.ValidationMessage);
    }

    [Fact]
    public void CreateNumberBox_populates_bounds_and_step()
    {
        NumericConfigurationOption numberBox = Assert.IsType<NumericConfigurationOption>(
            PluginConfigurationHelper.CreateNumberBox(
                "count",
                "Count",
                "How many",
                "AdminCount",
                defaultValue: 5,
                required: true,
                placeholder: "0-10",
                minValue: 0,
                maxValue: 10,
                step: 0.5,
                validationMessage: "Out of range"
            )
        );

        Assert.Equal(PluginConfigurationType.NumberBox, numberBox.Type);
        Assert.Equal("count", numberBox.Key);
        Assert.Equal(5.0, numberBox.DefaultValue);
        Assert.True(numberBox.Required);
        Assert.Equal("0-10", numberBox.Placeholder);
        Assert.Equal(0, numberBox.MinValue);
        Assert.Equal(10, numberBox.MaxValue);
        Assert.Equal(0.5, numberBox.StepValue);
        Assert.Equal("Out of range", numberBox.ValidationMessage);
        Assert.Equal("AdminCount", numberBox.TranslationKey);
    }

    [Fact]
    public void CreateNumberBox_defaults_to_zero_and_no_bounds()
    {
        NumericConfigurationOption numberBox = Assert.IsType<NumericConfigurationOption>(
            PluginConfigurationHelper.CreateNumberBox("key", "name", "description", "translation")
        );

        Assert.Equal(0.0, numberBox.DefaultValue);
        Assert.False(numberBox.Required);
        Assert.Null(numberBox.Placeholder);
        Assert.Null(numberBox.MinValue);
        Assert.Null(numberBox.MaxValue);
        Assert.Null(numberBox.StepValue);
        Assert.Null(numberBox.ValidationMessage);
    }
}
