using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Notifications;

namespace SystemService.DAL.Configurations.Notifications
{
    public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
    {
        public void Configure(EntityTypeBuilder<Notification> builder)
        {
            builder.ToTable("Notifications");
            builder.HasKey(n => n.NotificationId);
            builder.Property(n => n.Type).HasMaxLength(50).IsRequired();
            builder.Property(n => n.Title).HasMaxLength(200).IsRequired();
            builder.Property(n => n.Message).HasMaxLength(1000).IsRequired();
            builder.Property(n => n.Link).HasMaxLength(500);
            // The bell: a user's notifications, newest first, and the unread count
            builder.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });
            builder.HasIndex(n => new { n.UserId, n.CreatedAt });

            builder.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
