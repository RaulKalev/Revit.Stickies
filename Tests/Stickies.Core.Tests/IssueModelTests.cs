using System;
using Stickies.Core.Models;
using Stickies.Core.Persistence;
using Xunit;

namespace Stickies.Core.Tests
{
    public class IssueModelTests
    {
        private static readonly IssueModel Open = new IssueModel { Guid = "template-guid", Name = "P123_EN" };
        private static readonly Func<string, bool> OnlyElExists = name => name == "P123_EL";

        [Fact]
        public void An_issue_without_a_model_shows_everywhere()
        {
            Assert.False(IssueModel.IsOther(null, Open, OnlyElExists)); // written before 0.3
            Assert.False(IssueModel.IsOther(new IssueModel(), Open, OnlyElExists));
        }

        [Fact]
        public void Another_guid_is_another_model()
        {
            Assert.True(IssueModel.IsOther(new IssueModel { Guid = "other", Name = "P123_EN" }, Open, null));
        }

        [Fact]
        public void Models_from_one_template_are_told_apart_by_name()
        {
            Assert.False(IssueModel.IsOther(new IssueModel { Guid = "template-guid", Name = "p123_en" }, Open, OnlyElExists));
            Assert.True(IssueModel.IsOther(new IssueModel { Guid = "template-guid", Name = "P123_EL" }, Open, OnlyElExists));
        }

        [Fact]
        public void Renaming_the_model_never_hides_its_issues()
        {
            var before = new IssueModel { Guid = "template-guid", Name = "P123_EN_old name" };
            Assert.False(IssueModel.IsOther(before, Open, OnlyElExists)); // no such file any more
            Assert.False(IssueModel.IsOther(before, Open, null));
        }

        [Fact]
        public void The_model_is_stored_and_the_marking_is_not()
        {
            var json = MarkupJson.Serialize(new Issue { Id = "20261014-093012-a3f9c1", Model = Open, IsOtherModel = true });
            Assert.Contains("\"model\"", json);
            Assert.DoesNotContain("therModel", json);
            var back = MarkupJson.Deserialize<Issue>(json);
            Assert.Equal("template-guid", back.Model.Guid);
            Assert.Equal("P123_EN", back.Model.Name);
            Assert.False(back.IsOtherModel);
        }
    }
}
