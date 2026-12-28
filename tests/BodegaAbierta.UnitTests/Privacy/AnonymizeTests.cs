using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Donors;

namespace BodegaAbierta.UnitTests.Privacy;

public sealed class AnonymizeTests
{
    private static readonly Guid FoodBankId = Guid.NewGuid();

    [Fact]
    public void An_anonymized_donor_keeps_its_id_and_type_but_no_personal_data()
    {
        var donor = new Donor(FoodBankId, "Persona Ficticia", DonorType.Individual, "persona@example.org", "555-0100");
        var id = donor.Id;

        donor.Anonymize();

        donor.Id.Should().Be(id);
        donor.FoodBankId.Should().Be(FoodBankId);
        donor.Type.Should().Be(DonorType.Individual);
        donor.Name.Should().Be(Donor.AnonymizedName);
        donor.Email.Should().BeNull();
        donor.Phone.Should().BeNull();
        donor.IsActive.Should().BeFalse();
    }

    [Fact]
    public void An_anonymized_donor_cannot_deliver_new_donations()
    {
        var donor = new Donor(FoodBankId, "Persona Ficticia", DonorType.Individual, null, null);
        donor.Anonymize();

        var act = donor.EnsureCanDonate;

        act.Should().Throw<DomainRuleException>().Which.Code.Should().Be("donor.inactive");
    }

    [Fact]
    public void An_anonymized_beneficiary_keeps_its_id_but_no_personal_data()
    {
        var beneficiary = new Beneficiary(FoodBankId, "Familia Ficticia", BeneficiaryType.Household, "555-0101");
        var id = beneficiary.Id;

        beneficiary.Anonymize();

        beneficiary.Id.Should().Be(id);
        beneficiary.Name.Should().Be(Beneficiary.AnonymizedName);
        beneficiary.Phone.Should().BeNull();
        beneficiary.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Anonymizing_twice_changes_nothing()
    {
        var donor = new Donor(FoodBankId, "Persona Ficticia", DonorType.Individual, "persona@example.org", null);

        donor.Anonymize();
        donor.Anonymize();

        donor.Name.Should().Be(Donor.AnonymizedName);
    }
}
