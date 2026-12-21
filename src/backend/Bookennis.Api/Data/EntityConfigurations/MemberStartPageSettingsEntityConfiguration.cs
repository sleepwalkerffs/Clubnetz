using Bookennis.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bookennis.Api.Data.EntityConfigurations;

public class MemberStartPageSettingsEntityConfiguration : IEntityTypeConfiguration<MemberStartPageSettings>
{
    public void Configure(EntityTypeBuilder<MemberStartPageSettings> builder)
    {
        builder.HasKey(x => x.MemberId);

        builder.HasOne<Member>()
            .WithOne()
            .HasForeignKey<MemberStartPageSettings>(x => x.MemberId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
