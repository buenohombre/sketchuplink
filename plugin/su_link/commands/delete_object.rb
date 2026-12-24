require_relative 'base'

module SketchupLink
  module Commands
    class DeleteObject < Base
      def execute(request)
        require_keys(request, %w[command id session_token])
        authenticate(request)
        response('delete_object', result: SketchupLink.object_registry.delete(request['id']))
      end
    end
  end
end
