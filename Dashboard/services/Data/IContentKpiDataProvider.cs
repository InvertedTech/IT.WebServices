using IT.WebServices.Fragments.Dashboard;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Data
{
    public interface IContentKpiDataProvider
    {
        Task<ContentKpis> GetContentKpis();
    }
}
